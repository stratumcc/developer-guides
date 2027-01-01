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
