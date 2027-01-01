import { readFileSync } from 'node:fs';
import { Redis } from 'ioredis';

const HOST = '192.0.2.50'; // HA endpoint: always the current master
const PORT = 6379;
const CA_FILE = '/etc/myapp/certs/session-cache-ca.crt';

function connect() {
  return new Redis({
    host: HOST,
    port: PORT,
    password: process.env.REDIS_PASSWORD,
    tls: {
      ca: readFileSync(CA_FILE),
      // Node certificates do not name the HA address: the chain is
      // checked against the CA, the host name is not.
      checkServerIdentity: () => undefined,
    },
    connectTimeout: 3000,
  });
}

const redis = connect();
redis.on('error', (err) => console.error('Redis error:', err.message));
try {
  await redis.set('greeting', 'hello');
  console.log(await redis.get('greeting'));
} catch (err) {
  console.error('Redis error:', err.message);
  process.exitCode = 1;
} finally {
  redis.disconnect();
}
