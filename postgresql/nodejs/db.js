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
