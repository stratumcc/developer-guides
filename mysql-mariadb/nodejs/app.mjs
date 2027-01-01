import express from 'express';
import { withRetry } from './db.mjs';

const app = express();
app.use(express.json());

app.post('/orders', async (req, res, next) => {
  const { requestId, item } = req.body;
  try {
    await withRetry((conn) =>
      conn.execute('INSERT INTO orders (request_id, item) VALUES (?, ?)', [
        requestId,
        item,
      ]),
    );
    res.status(201).end();
  } catch (err) {
    // 1062: an earlier attempt stored this request_id already.
    if (err.errno === 1062) return res.status(200).end();
    next(err);
  }
});

app.listen(3000);
