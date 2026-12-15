# Redis connection configuration

Gateway requires Redis. Admin can run without it, but ephemeral keys held
in local memory work on only one instance and media cleanup budgets reset on
restart. Set `REDIS_URL` on both hosts for shared state. The
[connection parser](../../Shared/ConduitLLM.Configuration/Utilities/RedisUrlParser.cs)
uses `CONDUIT_REDIS_CONNECTION_STRING` only when `REDIS_URL` is missing or
blank. An invalid primary value fails startup even with a valid fallback.

## Choose a connection format

Both variables accept a URI, a TCP endpoint (including bracketed IPv6) or
a StackExchange.Redis options string. Use the options format for multiple
endpoints or settings outside the URI parser's supported set.

```text
redis://redis:6379
redis://:password@redis:6379/2
rediss://acl-user:password@redis.example:6380/2
redis.example:6380,user=acl-user,password=password,defaultDatabase=2,ssl=true,sslHost=redis.example
```

- **Credentials.** In URIs use `username:password` or `:password`. Encode
  reserved characters once. Options strings take literal values. Avoid commas,
  control characters and leading or trailing whitespace in credentials and
  `sslHost`. Do not log serialized options, which can contain the password.
- **TLS.** `rediss` requires TLS and rejects `ssl=false`. The URI hostname
  supplies the TLS identity unless `sslHost` overrides it. URI ports default
  to 6379 even with TLS. Endpoint and options strings default to 6380 with
  TLS and 6379 otherwise.
- **Database.** Use a nonnegative database number in the URI path, or omit
  it. In an options string use `defaultDatabase`. Fragments are invalid.
- **URI options.** Use each key once. The parser accepts positive integer
  timeouts (`connectTimeout`, `syncTimeout`, `asyncTimeout`), nonnegative
  `connectRetry` and `keepAlive`, booleans `abortConnect` and `ssl`, and
  `sslHost`. Defaults include `abortConnect=false`, `connectTimeout=10000`
  and `syncTimeout=10000`.

## Existing Admin cache settings

[Admin](../../Services/ConduitLLM.Admin/Program.Services.cs) uses the `conduit:`
prefix for its distributed cache with host Redis configured. When both host
variables are blank or absent, `Cache__CacheType=Redis` and
`Cache__RedisConnectionString` together select a legacy cache for ephemeral
master keys and async tasks. Its `Cache__RedisInstanceName` defaults to
`conduitllm-cache`.

These legacy settings apply only to that cache. The
[application cache](application-cache.md), Data Protection, media cleanup
budget and Gateway still depend on host Redis configuration for shared state.
