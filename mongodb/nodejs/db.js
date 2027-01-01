const { MongoClient } = require('mongodb');

const URI = 'mongodb://192.0.2.50:27017/'; // HA endpoint
const CA_FILE = '/etc/myapp/certs/catalog-mongo-ca.crt';

const OPTIONS = {
  directConnection: true,
  auth: { username: 'catalog_app', password: process.env.DB_PASSWORD },
  authSource: 'admin',
  tls: true,
  tlsCAFile: CA_FILE,
  // Node certificates do not name the HA address: chain only.
  tlsAllowInvalidHostnames: true,
  writeConcern: { w: 'majority' },
  retryWrites: true,
  connectTimeoutMS: 5000,
  serverSelectionTimeoutMS: 15000,
};

function connect(extra = {}) {
  return new MongoClient(URI, { ...OPTIONS, ...extra });
}

async function main() {
  const client = connect();
  try {
    const products = client.db('catalog').collection('products');
    console.log(await products.findOne({ sku: 'A-100' }));
  } finally {
    await client.close();
  }
}

if (require.main === module) {
  main().catch((err) => {
    console.error('MongoDB error:', err.message);
    process.exitCode = 1;
  });
}

module.exports = { connect };
