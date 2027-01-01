const express = require('express');
const mongoose = require('mongoose');

const Product = mongoose.model(
  'Product',
  new mongoose.Schema({ sku: String, qty: Number }),
);

const app = express();

// Express 5 passes a rejected promise to its error handler.
app.get('/products/:sku', async (req, res) => {
  const product = await Product.findOne({ sku: req.params.sku }).lean();
  if (!product) return res.sendStatus(404);
  res.json(product);
});

async function start() {
  await mongoose.connect('mongodb://192.0.2.50:27017/catalog', {
    directConnection: true,
    user: 'catalog_app',
    pass: process.env.DB_PASSWORD,
    authSource: 'admin',
    tls: true,
    tlsCAFile: '/etc/myapp/certs/catalog-mongo-ca.crt',
    tlsAllowInvalidHostnames: true,
    writeConcern: { w: 'majority' },
    serverSelectionTimeoutMS: 15000,
  });
  app.listen(3000);
}

start().catch((err) => {
  console.error('Start-up failed:', err.message);
  process.exit(1);
});
