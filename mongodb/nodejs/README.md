# MongoDB and Percona Server for MongoDB: JavaScript Node.js driver, Express and Mongoose

From the [Stratum CC Developer Guide: MongoDB and Percona Server for MongoDB](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use the `mongodb` package 7.x or 8.x. The `auth` option keeps the password out of the URI, so it needs no encoding (in a URI use `encodeURIComponent`).

### 1. Core driver (mongodb)

**`db.js`**

```javascript
const { MongoClient } = require('mongodb');

const URI = 'mongodb://192.0.2.50:27017/'; // HA endpoint
const CA_FILE = '/etc/myapp/certs/catalog-mongo-ca.crt';

const OPTIONS = {
  directConnection: true,
  auth: { username: 'catalog_app', password: process.env.DB_PASSWORD },
  authSource: 'admin',
  tls: true,
  tlsCAFile: CA_FILE,
  // Node certificates do not name the HA address: chain only.
  tlsAllowInvalidHostnames: true,
  writeConcern: { w: 'majority' },
  retryWrites: true,
  connectTimeoutMS: 5000,
  serverSelectionTimeoutMS: 15000,
};

function connect(extra = {}) {
  return new MongoClient(URI, { ...OPTIONS, ...extra });
}

async function main() {
  const client = connect();
  try {
    const products = client.db('catalog').collection('products');
    console.log(await products.findOne({ sku: 'A-100' }));
  } finally {
    await client.close();
  }
}

if (require.main === module) {
  main().catch((err) => {
    console.error('MongoDB error:', err.message);
    process.exitCode = 1;
  });
}

module.exports = { connect };
```

### 2. Pool options and retry helper (mongodb)

**`orders.js`**

```javascript
const { MongoNetworkError, MongoServerError } = require('mongodb');
const { connect } = require('./db');

const TRANSIENT_CODES = [10107, 189, 11602];
const MAX_ATTEMPTS = 5;

// One client per process: it holds the connection pool.
const client = connect({
  maxPoolSize: 50,
  minPoolSize: 5,
  maxIdleTimeMS: 600000,
});
const orders = client.db('catalog').collection('orders');

function isTransient(err) {
  return (
    err instanceof MongoNetworkError ||
    (err instanceof MongoServerError && TRANSIENT_CODES.includes(err.code))
  );
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

// The driver retries a write once; an election can last longer than that.
async function withRetry(op) {
  let delay = 500;
  for (let attempt = 1; ; attempt++) {
    try {
      return await op();
    } catch (err) {
      if (attempt >= MAX_ATTEMPTS || !isTransient(err)) throw err;
      await sleep(delay);
      delay = Math.min(delay * 2, 8000);
    }
  }
}

// The caller makes orderKey, so a repeat finds the existing order.
function placeOrder(orderKey, sku) {
  return withRetry(() =>
    orders.updateOne(
      { _id: orderKey },
      { $setOnInsert: { sku, qty: 1 } },
      { upsert: true },
    ),
  );
}

module.exports = { client, placeOrder };
```

For a multi-document change use `session.withTransaction(async () => { ... })` and end the session in `finally`; the callback API retries by itself.

### 3. Framework: Express with Mongoose (express 5, mongoose)

**`server.js`**

```javascript
const express = require('express');
const mongoose = require('mongoose');

const Product = mongoose.model(
  'Product',
  new mongoose.Schema({ sku: String, qty: Number }),
);

const app = express();

// Express 5 passes a rejected promise to its error handler.
app.get('/products/:sku', async (req, res) => {
  const product = await Product.findOne({ sku: req.params.sku }).lean();
  if (!product) return res.sendStatus(404);
  res.json(product);
});

async function start() {
  await mongoose.connect('mongodb://192.0.2.50:27017/catalog', {
    directConnection: true,
    user: 'catalog_app',
    pass: process.env.DB_PASSWORD,
    authSource: 'admin',
    tls: true,
    tlsCAFile: '/etc/myapp/certs/catalog-mongo-ca.crt',
    tlsAllowInvalidHostnames: true,
    writeConcern: { w: 'majority' },
    serverSelectionTimeoutMS: 15000,
  });
  app.listen(3000);
}

start().catch((err) => {
  console.error('Start-up failed:', err.message);
  process.exit(1);
});
```

Mongoose passes the TLS options to the driver; `user` and `pass` are its names for the driver's `auth` option.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, list the members with `replicaSet: 'catalog-mongo'` and leave the host name check on: `mongodb://192.0.2.11:27017,192.0.2.12:27017,192.0.2.13:27017/`. The driver then finds the primary and follows elections itself. This works and Stratum's console names it a good choice for drivers that support it; this guide uses the HA endpoint as its one default.

---

[All languages for MongoDB and Percona Server for MongoDB](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
