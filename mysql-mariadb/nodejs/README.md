# Percona XtraDB Cluster and MariaDB Galera: JavaScript Node.js mysql2, Express and Sequelize

From the [Stratum CC Developer Guide: Percona XtraDB Cluster and MariaDB Galera](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


mysql2 3.x works with both servers. With `rejectUnauthorized: true` it verifies the chain; it checks the host name only when `verifyIdentity: true` is set and the host is a DNS name, never for an IP address.

### 1. Core driver (mysql2)

**`connect.mjs`**

```javascript
import { readFileSync } from 'node:fs';
import mysql from 'mysql2/promise';

const DB_HOST = '192.0.2.50';
const CA_FILE = '/etc/myapp/certs/orders-galera-ca.crt';

function connect() {
  return mysql.createConnection({
    host: DB_HOST,
    port: 3306,
    database: 'orders',
    user: 'orders_app',
    password: process.env.DB_PASSWORD,
    // The HA address is not in the node certificates: chain check only.
    ssl: { ca: readFileSync(CA_FILE, 'utf8'), rejectUnauthorized: true },
    connectTimeout: 5000,
  });
}

async function main() {
  const conn = await connect();
  try {
    const [rows] = await conn.query('SELECT @@hostname AS node');
    console.log(`Connected to ${rows[0].node}`);
  } finally {
    await conn.end();
  }
}

main().catch((err) => {
  console.error(`Database error: ${err.message}`);
  process.exit(1);
});
```

### 2. Pool and retry (mysql2 createPool)

**`db.mjs`**

```javascript
import { readFileSync } from 'node:fs';
import { setTimeout as sleep } from 'node:timers/promises';
import mysql from 'mysql2/promise';

const CA_FILE = '/etc/myapp/certs/orders-galera-ca.crt';
const TRANSIENT = new Set([1213, 1205, 1047, 1290, 2006, 2013]);
const LINK_LOST = new Set([
  'PROTOCOL_CONNECTION_LOST',
  'ECONNRESET',
  'ETIMEDOUT',
]);
const MAX_ATTEMPTS = 5;
const MAX_DELAY_MS = 8000;

export const pool = mysql.createPool({
  host: '192.0.2.50',
  port: 3306,
  database: 'orders',
  user: 'orders_app',
  password: process.env.DB_PASSWORD,
  ssl: { ca: readFileSync(CA_FILE, 'utf8'), rejectUnauthorized: true },
  connectTimeout: 5000,
  connectionLimit: 10,
  maxIdle: 10,
  idleTimeout: 60000,
  enableKeepAlive: true,
});

export function isTransient(err) {
  return TRANSIENT.has(err.errno) || LINK_LOST.has(err.code);
}

// Runs work(conn) in one transaction, again on a transient error.
export async function withRetry(work) {
  let delay = 500;
  for (let attempt = 1; ; attempt++) {
    let conn;
    try {
      conn = await pool.getConnection();
      await conn.beginTransaction();
      const result = await work(conn);
      await conn.commit();
      return result;
    } catch (err) {
      // Closing the connection rolls the transaction back and keeps a
      // broken connection out of the pool.
      conn?.destroy();
      conn = undefined;
      if (attempt >= MAX_ATTEMPTS || !isTransient(err)) throw err;
      await sleep(delay);
      delay = Math.min(delay * 2, MAX_DELAY_MS);
    } finally {
      conn?.release();
    }
  }
}
```

### 3. Framework: Express (express + mysql2 pool)

**`app.mjs`**

```javascript
import express from 'express';
import { withRetry } from './db.mjs';

const app = express();
app.use(express.json());

app.post('/orders', async (req, res, next) => {
  const { requestId, item } = req.body;
  try {
    await withRetry((conn) =>
      conn.execute('INSERT INTO orders (request_id, item) VALUES (?, ?)', [
        requestId,
        item,
      ]),
    );
    res.status(201).end();
  } catch (err) {
    // 1062: an earlier attempt stored this request_id already.
    if (err.errno === 1062) return res.status(200).end();
    next(err);
  }
});

app.listen(3000);
```

**`sequelize.mjs`**

```javascript
import { readFileSync } from 'node:fs';
import { Sequelize } from 'sequelize';

const CA_FILE = '/etc/myapp/certs/orders-galera-ca.crt';

export const sequelize = new Sequelize(
  'orders',
  'orders_app',
  process.env.DB_PASSWORD,
  {
    host: '192.0.2.50',
    port: 3306,
    dialect: 'mysql', // uses mysql2
    dialectOptions: {
      ssl: { ca: readFileSync(CA_FILE, 'utf8'), rejectUnauthorized: true },
      connectTimeout: 5000,
    },
    retry: { max: 5 },
  },
);
```

> [!NOTE]
> **Other ways to connect**
>
> Connecting to one node address works and is supported, but mysql2 does not move to another node by itself, and it checks the host name only for DNS names. It is not the default in this guide; consider it only when the cluster has no HA endpoint, and then let the application pick a node that accepts writes.

---

[All languages for Percona XtraDB Cluster and MariaDB Galera](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
