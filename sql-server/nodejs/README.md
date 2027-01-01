# Microsoft SQL Server: JavaScript Node.js: mssql (tedious), pool and Express

From the [Stratum CC Developer Guide: Microsoft SQL Server](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


The `mssql` package runs on the tedious driver and passes its `options` object through to tedious unchanged. tedious takes the CA file through `cryptoCredentialsDetails` and checks the certificate against the server address. The examples are ES modules (Node.js 20 or later).

### 1. Core driver (mssql over tedious)

**`config.js`**

```javascript
import fs from 'node:fs';

const CA_FILE = '/etc/myapp/certs/erp-sqlserver-ca.crt';

export const config = {
  server: '192.0.2.50', // Stratum HA address
  port: 1433,
  database: 'erp',
  user: 'erp_app',
  password: process.env.DB_PASSWORD,
  connectionTimeout: 5000,
  requestTimeout: 30000,
  options: {
    encrypt: 'strict',
    trustServerCertificate: false,
    cryptoCredentialsDetails: { ca: fs.readFileSync(CA_FILE) },
  },
};
```

**`connect.js`**

```javascript
import sql from 'mssql';
import { config } from './config.js';

const pool = new sql.ConnectionPool(config);
try {
  await pool.connect();
  const result = await pool
    .request()
    .input('id', sql.Int, 42)
    .query('SELECT name FROM dbo.customers WHERE id = @id');
  console.log(result.recordset[0]?.name ?? 'not found');
} catch (err) {
  console.error('query failed:', err.message);
  process.exitCode = 1;
} finally {
  await pool.close();
}
```

### 2. Pool and retry (mssql.ConnectionPool, Transaction)

**`db.js`**

```javascript
import sql from 'mssql';
import { config } from './config.js';

const TRANSIENT_CODES = new Set([
  233, 596, 976, 978, 983, 1205, 3906, 4060, 10053, 10054,
]);
const NETWORK_CODES = new Set([
  'ESOCKET', 'ETIMEOUT', 'ECONNCLOSED', 'ECONNRESET',
]);
const MAX_ATTEMPTS = 5;

export const pool = new sql.ConnectionPool({
  ...config,
  pool: { max: 20, min: 0, idleTimeoutMillis: 30000 },
});
pool.on('error', (err) => console.error('pool error:', err.message));
await pool.connect();

export function isTransient(err) {
  return TRANSIENT_CODES.has(err.number) || NETWORK_CODES.has(err.code);
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

export async function withRetry(work) {
  let delay = 500;
  for (let attempt = 1; ; attempt++) {
    const tx = new sql.Transaction(pool);
    try {
      await tx.begin();
      const result = await work(tx);
      await tx.commit();
      return result;
    } catch (err) {
      // After a failover the server has already ended the transaction.
      await tx.rollback().catch((e) => console.warn('rollback:', e.message));
      if (!isTransient(err) || attempt >= MAX_ATTEMPTS) throw err;
      await sleep(delay);
      delay = Math.min(delay * 2, 8000);
    }
  }
}
```

### 3. Framework: Express (a route using the pool)

**`app.js`**

```javascript
import express from 'express';
import sql from 'mssql';
import { withRetry } from './db.js';

const INSERT_ORDER = `
  IF NOT EXISTS (SELECT 1 FROM dbo.orders WHERE order_key = @key)
    INSERT INTO dbo.orders (order_key, total) VALUES (@key, @total)`;

const app = express();
app.use(express.json());

app.post('/orders', async (req, res, next) => {
  // The client sends orderKey; a retried commit cannot insert twice.
  const { orderKey, total } = req.body;
  try {
    await withRetry((tx) =>
      tx
        .request()
        .input('key', sql.UniqueIdentifier, orderKey)
        .input('total', sql.Decimal(12, 2), total)
        .query(INSERT_ORDER),
    );
    res.status(201).end();
  } catch (err) {
    next(err);
  }
});

app.listen(3000, () => console.log('listening on port 3000'));
```

Sequelize passes `dialectOptions.options` to tedious unchanged.

> [!NOTE]
> **Other ways to connect**
>
> Connecting to a node directly is supported, but it is not the default in this guide. Consider it only when the cluster has no HA endpoint: connect to the current primary's own address (`server: '192.0.2.11'`) with the same settings, then change the address after every switchover or failover. Reports can read from a secondary's own address with `readOnlyIntent: true`.

---

[All languages for Microsoft SQL Server](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
