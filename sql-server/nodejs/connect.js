import sql from 'mssql';
import { config } from './config.js';

const pool = new sql.ConnectionPool(config);
try {
  await pool.connect();
  const result = await pool
    .request()
    .input('id', sql.Int, 42)
    .query('SELECT name FROM dbo.customers WHERE id = @id');
  console.log(result.recordset[0]?.name ?? 'not found');
} catch (err) {
  console.error('query failed:', err.message);
  process.exitCode = 1;
} finally {
  await pool.close();
}
