const express = require('express');
const { withRetry } = require('./db');

const INSERT_PAYMENT = `INSERT INTO payments (idempotency_key, amount)
  VALUES ($1, $2) ON CONFLICT (idempotency_key) DO NOTHING`;

const app = express();
app.use(express.json());

app.post('/payments', async (req, res, next) => {
  // The caller sends an idempotency key, so a repeated request is safe.
  const { key, amount } = req.body;
  try {
    await withRetry((client) => client.query(INSERT_PAYMENT, [key, amount]));
    res.status(201).end();
  } catch (err) {
    next(err);
  }
});

app.listen(8080);
