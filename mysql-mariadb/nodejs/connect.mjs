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
