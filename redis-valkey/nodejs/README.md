# Redis and Valkey: JavaScript ioredis, node-redis and Express

From the [Stratum CC Developer Guide: Redis and Valkey](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


ioredis 5 or later and node-redis 5 or later pass the `tls` options to Node's `tls.connect()`. connect-redis 9 or later accepts only node-redis clients.

### 1. Core driver (ioredis)

**`connect.js`**

```javascript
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
```

### 2. Client with retries (redis (node-redis))

**`client.js`**

```javascript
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
```

### 3. Framework: Express (express-session with connect-redis)

**`app.js`**

```javascript
import express from 'express';
import session from 'express-session';
import { RedisStore } from 'connect-redis';
import { client } from './client.js';

const app = express();
app.use(
  session({
    store: new RedisStore({ client, prefix: 'myapp:sess:' }),
    secret: process.env.SESSION_SECRET,
    resave: false,
    saveUninitialized: false,
    cookie: { secure: true, httpOnly: true, sameSite: 'lax' },
  }),
);

app.get('/', (req, res) => {
  req.session.views = (req.session.views ?? 0) + 1;
  res.json({ views: req.session.views });
});

app.listen(8080);
```

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, ioredis takes `sentinels` and `name: 'stratum'` with `sentinelTLS` and `enableTLSForSentinelMode: true`, and node-redis has `createSentinel()`. Both ask the Sentinels for the master and keep the host name check on.

---

[All languages for Redis and Valkey](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
