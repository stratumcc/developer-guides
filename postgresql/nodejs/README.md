# PostgreSQL: JavaScript node-postgres (pg), Express and Prisma

From the [Stratum CC Developer Guide: PostgreSQL](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use `pg` 8.11 or later. The examples connect to the HA address and verify the chain against the cluster CA.

### 1. Core driver (pg)

**`connect.js`**

```javascript
const fs = require('node:fs');
const { Client } = require('pg');

const CA_FILE = '/etc/myapp/certs/billing-pg-ca.crt';

const config = {
  host: '192.0.2.50', // HA address: always the current primary
  port: 5432,
  database: 'billing',
  user: 'billing_app',
  password: process.env.DB_PASSWORD,
  connectionTimeoutMillis: 5000,
  ssl: {
    ca: fs.readFileSync(CA_FILE, 'utf8'),
    rejectUnauthorized: true,
    // Node certificates do not name the virtual IP: check the chain only.
    checkServerIdentity: () => undefined,
  },
};

async function main() {
  const client = new Client(config);
  await client.connect();
  try {
    const { rows } = await client.query(
      'SELECT inet_server_addr() AS node, pg_is_in_recovery() AS standby',
    );
    console.log(`Connected to ${rows[0].node} (standby: ${rows[0].standby})`);
  } finally {
    await client.end();
  }
}

module.exports = { config };

if (require.main === module) {
  main().catch((err) => {
    console.error(`Connection failed: ${err.message}`);
    process.exit(1);
  });
}
```

Pass TLS settings in the `ssl` object, not as `sslmode` in a connection string: a string setting replaces the object.

### 2. Pool and retry helper (pg.Pool)

**`db.js`**

```javascript
const { Pool } = require('pg');
const { config } = require('./connect');

const TRANSIENT = new Set([
  '57P01', '57P02', '57P03', '25006', '40001', '40P01',
]);
const NETWORK = new Set(['ECONNRESET', 'ECONNREFUSED', 'ETIMEDOUT', 'EPIPE']);
const MAX_ATTEMPTS = 5;

const pool = new Pool({
  ...config,
  max: 20,
  idleTimeoutMillis: 30000,
  maxLifetimeSeconds: 300, // replace connections after five minutes
});

// A failover can drop idle clients: log it instead of crashing.
pool.on('error', (err) => console.error(`Idle client lost: ${err.message}`));

function isTransient(err) {
  const code = err.code ?? '';
  return (
    code.startsWith('08') ||
    TRANSIENT.has(code) ||
    NETWORK.has(code) ||
    /Connection terminated/i.test(err.message)
  );
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

async function withRetry(work) {
  let delay = 500;
  for (let attempt = 1; ; attempt++) {
    let client;
    try {
      client = await pool.connect();
      await client.query('BEGIN');
      const result = await work(client);
      await client.query('COMMIT');
      client.release();
      return result;
    } catch (err) {
      // Passing the error destroys the client instead of reusing it.
      client?.release(err);
      if (!isTransient(err) || attempt === MAX_ATTEMPTS) throw err;
      await sleep(delay);
      delay = Math.min(delay * 2, 8000);
    }
  }
}

module.exports = { pool, withRetry };
```

### 3. Framework: Express (express + Prisma)

**`app.js`**

```javascript
const express = require('express');
const { withRetry } = require('./db');

const INSERT_PAYMENT = `INSERT INTO payments (idempotency_key, amount)
  VALUES ($1, $2) ON CONFLICT (idempotency_key) DO NOTHING`;

const app = express();
app.use(express.json());

app.post('/payments', async (req, res, next) => {
  // The caller sends an idempotency key, so a repeated request is safe.
  const { key, amount } = req.body;
  try {
    await withRetry((client) => client.query(INSERT_PAYMENT, [key, amount]));
    res.status(201).end();
  } catch (err) {
    next(err);
  }
});

app.listen(8080);
```

**`prisma.ts`**

```typescript
import { PrismaPg } from '@prisma/adapter-pg';
import { PrismaClient } from './generated/prisma/client';
import { config } from './connect';

// Prisma 7 with the pg adapter takes the same node-postgres options.
const adapter = new PrismaPg({ ...config, max: 20, maxLifetimeSeconds: 300 });

export const prisma = new PrismaClient({ adapter });
```

With the pg adapter, TLS comes from the `ssl` object above. The code is for Prisma 7 (`prisma generate` with the `prisma-client` generator); Prisma 8 has no client generation step, so keep the CLI and `@prisma/client` on the same major version.

> [!NOTE]
> **Other ways to connect**
>
> node-postgres connects to one host and cannot pick the primary from a list. Without an HA endpoint, the `postgres` package (postgres.js) accepts several hosts with `target_session_attrs: 'read-write'`.

---

[All languages for PostgreSQL](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
