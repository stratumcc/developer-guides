# MongoDB and Percona Server for MongoDB: PHP mongodb extension, mongodb/mongodb library and Laravel

From the [Stratum CC Developer Guide: MongoDB and Percona Server for MongoDB](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Install the `mongodb` extension 2.x (PECL) and the `mongodb/mongodb` library 2.x with Composer; both need PHP 8.1 or later. Credentials go in the options array, so the password needs no URL encoding. The settings live in one file that both examples load.

### 1. Core driver (ext-mongodb (MongoDB\Driver))

**`config.php`**

```php
<?php

declare(strict_types=1);

const MONGO_URI = 'mongodb://192.0.2.50:27017/'; // HA endpoint
const CA_FILE = '/etc/myapp/certs/catalog-mongo-ca.crt';

function mongoOptions(): array
{
    $password = getenv('DB_PASSWORD');
    if ($password === false) {
        throw new RuntimeException('DB_PASSWORD is not set');
    }

    // Node certificates do not name the HA address: check the chain only.
    return [
        'directConnection'         => true,
        'username'                 => 'catalog_app',
        'password'                 => $password,
        'authSource'               => 'admin',
        'tls'                      => true,
        'tlsCAFile'                => CA_FILE,
        'tlsAllowInvalidHostnames' => true,
        'w'                        => 'majority',
        'retryWrites'              => true,
        'connectTimeoutMS'         => 5000,
        'serverSelectionTimeoutMS' => 15000,
    ];
}
```

**`connect.php`**

```php
<?php

declare(strict_types=1);

use MongoDB\Driver\Manager;
use MongoDB\Driver\Query;

require __DIR__ . '/config.php';

function connect(): Manager
{
    return new Manager(MONGO_URI, mongoOptions());
}

try {
    $manager = connect();
    $query = new Query(['sku' => 'A-100'], ['limit' => 1]);
    foreach ($manager->executeQuery('catalog.products', $query) as $product) {
        echo $product->sku, ': ', $product->qty, PHP_EOL;
    }
} catch (Exception $e) {
    fwrite(STDERR, 'MongoDB error: ' . $e->getMessage() . PHP_EOL);
    exit(1);
}
```

### 2. Library and retry helper (mongodb/mongodb (there is no PDO driver for MongoDB))

PDO does not exist for MongoDB. The common client library is `mongodb/mongodb`, which builds on the extension and takes the same URI and options. PHP has no pool settings: each process keeps its connections and reuses them for later requests.

**`orders.php`**

```php
<?php

declare(strict_types=1);

use MongoDB\Client;
use MongoDB\Collection;
use MongoDB\Driver\Exception\ConnectionException;
use MongoDB\Driver\Exception\ServerException;

require __DIR__ . '/vendor/autoload.php';
require __DIR__ . '/config.php';

const TRANSIENT_CODES = [10107, 189, 11602];
const MAX_ATTEMPTS = 5;

function isTransient(Throwable $e): bool
{
    if ($e instanceof ConnectionException) {
        return true;
    }
    if ($e instanceof ServerException
        && in_array($e->getCode(), TRANSIENT_CODES, true)) {
        return true;
    }
    // A failed write wraps the network error as its previous exception.
    $previous = $e->getPrevious();
    return $previous !== null && isTransient($previous);
}

// The driver retries a write once; an election can last longer than that.
function withRetry(callable $op): mixed
{
    $delay = 0.5;
    for ($attempt = 1; ; $attempt++) {
        try {
            return $op();
        } catch (Throwable $e) {
            if ($attempt >= MAX_ATTEMPTS || !isTransient($e)) {
                throw $e;
            }
            usleep((int) ($delay * 1_000_000));
            $delay = min($delay * 2, 8.0);
        }
    }
}

// The caller makes $orderKey, so a repeat finds the existing order.
function placeOrder(Collection $orders, string $orderKey, string $sku): void
{
    withRetry(fn () => $orders->updateOne(
        ['_id' => $orderKey],
        ['$setOnInsert' => ['sku' => $sku, 'qty' => 1]],
        ['upsert' => true],
    ));
}

$client = new Client(MONGO_URI, mongoOptions());
placeOrder($client->getCollection('catalog', 'orders'), $argv[1], 'A-100');
```

For a multi-document change use `MongoDB\with_transaction($session, $callback)`: it retries the callback on its own; do not wrap it in `withRetry`.

### 3. Framework: Laravel (mongodb/laravel-mongodb 5.x)

**`.env`**

```dotenv
MONGODB_URI="mongodb://192.0.2.50:27017/"
MONGODB_CA=/etc/myapp/certs/catalog-mongo-ca.crt
DB_USERNAME=catalog_app
# DB_PASSWORD comes from the server environment or a secret store
```

**`config/database.php`**

```php
'connections' => [
    'mongodb' => [
        'driver'   => 'mongodb',
        'dsn'      => env('MONGODB_URI'),
        'database' => 'catalog',
        'options'  => [
            'directConnection'         => true,
            'username'                 => env('DB_USERNAME'),
            'password'                 => env('DB_PASSWORD'),
            'authSource'               => 'admin',
            'tls'                      => true,
            'tlsCAFile'                => env('MONGODB_CA'),
            'tlsAllowInvalidHostnames' => true,
            'w'                        => 'majority',
            'retryWrites'              => true,
            'connectTimeoutMS'         => 5000,
            'serverSelectionTimeoutMS' => 15000,
        ],
    ],
],
```

**`app/Models/Product.php`**

```php
<?php

namespace App\Models;

use MongoDB\Laravel\Eloquent\Model;

class Product extends Model
{
    protected $connection = 'mongodb';
    protected $table = 'products';
    protected $fillable = ['sku', 'qty'];
}
```

The `options` array is passed to the MongoDB client as URI options; `driver_options` is for library settings. A query such as `Product::where('sku', 'A-100')->first()` then runs on the primary.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, list the members and name the replica set: `mongodb://192.0.2.11:27017,192.0.2.12:27017,192.0.2.13:27017/` with `'replicaSet' => 'catalog-mongo'`, and drop `directConnection` and `tlsAllowInvalidHostnames`. The driver then finds the primary and follows elections itself, with the full host name check. This works and Stratum's console names it a good choice for drivers that support it; this guide uses the HA endpoint as its one default.

---

[All languages for MongoDB and Percona Server for MongoDB](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
