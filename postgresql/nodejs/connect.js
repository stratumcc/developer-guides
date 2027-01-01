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
