import express from 'express';
import sql from 'mssql';
import { withRetry } from './db.js';

const INSERT_ORDER = `
  IF NOT EXISTS (SELECT 1 FROM dbo.orders WHERE order_key = @key)
    INSERT INTO dbo.orders (order_key, total) VALUES (@key, @total)`;

const app = express();
app.use(express.json());

app.post('/orders', async (req, res, next) => {
  // The client sends orderKey; a retried commit cannot insert twice.
  const { orderKey, total } = req.body;
  try {
    await withRetry((tx) =>
      tx
        .request()
        .input('key', sql.UniqueIdentifier, orderKey)
        .input('total', sql.Decimal(12, 2), total)
        .query(INSERT_ORDER),
    );
    res.status(201).end();
  } catch (err) {
    next(err);
  }
});

app.listen(3000, () => console.log('listening on port 3000'));
