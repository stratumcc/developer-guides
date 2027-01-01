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
