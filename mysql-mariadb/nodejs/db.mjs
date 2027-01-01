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
