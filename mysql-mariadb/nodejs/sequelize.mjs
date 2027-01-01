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
