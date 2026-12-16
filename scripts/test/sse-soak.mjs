const baseUrl = (process.env.CONDUIT_BASE_URL ?? "http://localhost:5000").replace(/\/$/, "");
const apiKey = process.env.CONDUIT_API_KEY;
const model = process.env.CONDUIT_MODEL;

function positiveInteger(name, fallback) {
  const value = Number(process.env[name] ?? fallback);
  if (!Number.isSafeInteger(value) || value < 1) throw new Error(`${name} must be a positive integer`);
  return value;
}

const concurrency = positiveInteger("CONDUIT_STREAM_CONCURRENCY", 20);
const requestsPerWorker = positiveInteger("CONDUIT_STREAM_REQUESTS_PER_WORKER", 5);
const maxTokens = positiveInteger("CONDUIT_STREAM_MAX_TOKENS", 128);
const timeoutMs = positiveInteger("CONDUIT_STREAM_TIMEOUT_MS", 120000);

if (!apiKey || !model) {
  throw new Error("CONDUIT_API_KEY and CONDUIT_MODEL are required");
}

const firstFlushMs = [];
const durationsMs = [];
let failures = 0;

async function runRequest(worker, iteration) {
  const started = performance.now();
  const response = await fetch(`${baseUrl}/v1/chat/completions`, {
    method: "POST",
    signal: AbortSignal.timeout(timeoutMs),
    headers: {
      authorization: `Bearer ${apiKey}`,
      "content-type": "application/json",
      accept: "text/event-stream",
    },
    body: JSON.stringify({
      model,
      stream: true,
      max_tokens: maxTokens,
      messages: [{ role: "user", content: `Count from 1 to 20 slowly. Run ${worker}-${iteration}.` }],
    }),
  });

  if (!response.ok || !response.body) {
    throw new Error(`HTTP ${response.status}: ${await response.text()}`);
  }

  const decoder = new TextDecoder();
  let buffered = "";
  let sawFirstEvent = false;
  let sawDone = false;

  for await (const value of response.body) {
    buffered += decoder.decode(value, { stream: true });
    const frames = buffered.split(/\r?\n\r?\n/);
    buffered = frames.pop() ?? "";
    for (const frame of frames) {
      const data = frame.split(/\r?\n/).filter(line => line.startsWith("data:"))
        .map(line => line.slice(5).trim()).join("\n");
      if (!data) continue;
      if (data === "[DONE]") {
        sawDone = true;
        break;
      }
      if (JSON.parse(data).error) throw new Error("Provider returned a streaming error");
      if (!sawFirstEvent) {
        sawFirstEvent = true;
        firstFlushMs.push(performance.now() - started);
      }
    }
    if (sawDone) break;
  }

  if (!sawFirstEvent || !sawDone) {
    throw new Error(`Incomplete stream: first=${sawFirstEvent}, done=${sawDone}`);
  }
  durationsMs.push(performance.now() - started);
}

async function worker(workerId) {
  for (let iteration = 0; iteration < requestsPerWorker; iteration += 1) {
    try {
      await runRequest(workerId, iteration);
    } catch (error) {
      failures += 1;
      console.error(`[${workerId}-${iteration}] ${error.message}`);
    }
  }
}

function percentile(values, fraction) {
  if (values.length === 0) return null;
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.min(sorted.length - 1, Math.floor(sorted.length * fraction))];
}

await Promise.all(Array.from({ length: concurrency }, (_, index) => worker(index)));

console.log(JSON.stringify({
  requests: concurrency * requestsPerWorker,
  failures,
  firstFlushMs: {
    p50: percentile(firstFlushMs, 0.50),
    p95: percentile(firstFlushMs, 0.95),
    p99: percentile(firstFlushMs, 0.99),
  },
  durationMs: {
    p50: percentile(durationsMs, 0.50),
    p95: percentile(durationsMs, 0.95),
    p99: percentile(durationsMs, 0.99),
  },
}, null, 2));

if (failures > 0) process.exitCode = 1;
