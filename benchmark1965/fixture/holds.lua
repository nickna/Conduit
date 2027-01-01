-- Use only on the isolated, idle Redis after both Gateway variants exit.
-- redis-cli --raw EVAL_RO '<this script>' 0 <group_id> [expected_settlements]
local limit = 200000
local group, expected = ARGV[1], ARGV[2]
if not group or not group:match('^[1-9]%d*$') or tonumber(group) > 2147483647 then
    return redis.error_reply('invalid fixture group')
end
if #KEYS ~= 0 or #ARGV > 2 or (expected and (not expected:match('^%d+$') or tonumber(expected) > limit)) then
    return redis.error_reply('invalid fixture arguments')
end

local suffix = ':group:' .. group
local totals = {
    'pending_spend', 'pending_spend_units', 'reserved_spend',
    'pending_spend_window_total_units', 'batch_job_reserved_units'
}
local result = {group_id = tonumber(group), passed = true}
for _, key in ipairs(totals) do
    local value = redis.call('GET', key .. suffix) or '0'
    result[key] = value
    if tonumber(value) ~= 0 then result.passed = false end
end
for _, key in ipairs({'spend_reservations', 'spend_reservations_started', 'spend_reservations_indeterminate'}) do
    result[key] = redis.call('HLEN', key .. suffix)
    if result[key] ~= 0 then result.passed = false end
end
result.expiries = redis.call('ZCARD', 'spend_reservation_expiry' .. suffix)
if result.expiries ~= 0 then result.passed = false end

local settled = 'spend_reservations_settled' .. suffix
result.settled = redis.call('HLEN', settled)
if result.settled > limit then return redis.error_reply('unexpected fixture size') end

-- COUNT is a hint. Bound pages and observations separately. HSCAN may repeat
-- fields, so only count a billing request once and never emit its identifier.
local seen, cursor = {}, '0'
result.scan_pages, result.scanned, result.unique_settlements = 0, 0, 0
result.invalid_ids, result.invalid_amounts = 0, 0
repeat
    if result.scan_pages >= 1024 then return redis.error_reply('fixture scan page limit') end
    local page = redis.call('HSCAN', settled, cursor, 'COUNT', 1024)
    cursor = page[1]
    local fields = page[2]
    result.scan_pages = result.scan_pages + 1
    result.scanned = result.scanned + #fields / 2
    if #fields % 2 ~= 0 or result.scanned > 2 * limit then
        return redis.error_reply('invalid fixture scan size')
    end
    for i = 1, #fields, 2 do
        local id, amount = fields[i], fields[i + 1]
        -- 10 prompt + 5 completion tokens at the fixture's rates in 1e-8 USD.
        if amount ~= '7500' then result.invalid_amounts = result.invalid_amounts + 1 end
        if not seen[id] then
            seen[id] = true
            result.unique_settlements = result.unique_settlements + 1
            if result.unique_settlements > result.settled then
                return redis.error_reply('fixture settlement count changed')
            end
            -- RequestAccountingContext uses Guid.NewGuid().ToString("N").
            if #id ~= 32 or not id:match('^[0-9a-f]+$') or id == '00000000000000000000000000000000' then
                result.invalid_ids = result.invalid_ids + 1
            end
        end
    end
until cursor == '0'
if result.invalid_amounts ~= 0 or result.invalid_ids ~= 0
    or result.unique_settlements ~= result.settled
    or (expected and tonumber(expected) ~= result.settled) then
    result.passed = false
end
return cjson.encode(result)
