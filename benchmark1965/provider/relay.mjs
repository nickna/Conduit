import { createServer, createConnection } from 'node:net';
import { existsSync } from 'node:fs';

// For an isolated Linux Docker container sharing the probe's network namespace.
// The unmodified .NET fixture listens only on 127.0.0.1:8081 in that namespace.
if (!existsSync('/.dockerenv')) throw Error('Run in the isolated provider container namespace only.');
createServer(client => {
  const upstream = createConnection(8081, '127.0.0.1');
  const close = () => { client.destroy(); upstream.destroy(); };
  client.setNoDelay(true).setTimeout(35000, close).on('error', close);
  upstream.setNoDelay(true).setTimeout(35000, close).on('error', close);
  client.on('close', () => upstream.destroy());
  upstream.on('close', () => client.end());
  client.pipe(upstream);
  upstream.pipe(client);
}).listen(8080, '0.0.0.0');
