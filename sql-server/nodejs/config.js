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
