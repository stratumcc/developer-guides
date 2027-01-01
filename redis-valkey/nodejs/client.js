import { readFileSync } from 'node:fs';
import { setTimeout as sleep } from 'node:timers/promises';
import { createClient, ErrorReply } from 'redis';

const CA_FILE = '/etc/myapp/certs/session-cache-ca.crt';
const MAX_ATTEMPTS = 5;
const TRANSIENT = ['READONLY', 'LOADING', 'MASTERDOWN'];

export const client = createClient({
  password: process.env.REDIS_PASSWORD,
  socket: {
    host: '192.0.2.50', // HA endpoint
    port: 6379,
    tls: true,
    ca: readFileSync(CA_FILE),
    checkServerIdentity: () => undefined, // the chain is still checked
    connectTimeout: 3000,
  },
});
client.on('error', (err) => console.error('Redis error:', err.message));
await client.connect();

export function isTransient(err) {
  if (err instanceof ErrorReply) {
    return TRANSIENT.some((code) => err.message.startsWith(code));
  }
  // Connection errors while the client reconnects.
  return !(err instanceof TypeError || err instanceof RangeError);
}

export async function withRetry(command) {
  let delay = 500;
  for (let attempt = 1; ; attempt++) {
    try {
      return await command();
    } catch (err) {
      if (!isTransient(err) || attempt >= MAX_ATTEMPTS) throw err;
    }
    await sleep(delay);
    delay = Math.min(delay * 2, 8000);
  }
}

// Resolves to true the first time a request ID is seen, false on a repeat.
export async function recordOnce(requestId) {
  const reply = await withRetry(() =>
    client.set(`req:${requestId}`, 'done', {
      condition: 'NX',
      expiration: { type: 'EX', value: 86400 },
    }),
  );
  // Replication is asynchronous: wait up to 1 s for one replica.
  if ((await client.wait(1, 1000)) < 1) {
    console.warn(`req:${requestId} is not on a replica yet`);
  }
  return reply === 'OK';
}
