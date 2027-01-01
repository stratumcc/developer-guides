# Percona XtraDB Cluster and MariaDB Galera: PHP mysqli, PDO MySQL and Laravel

From the [Stratum CC Developer Guide: Percona XtraDB Cluster and MariaDB Galera](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Both mysqli and PDO use mysqlnd, which always checks the certificate chain and the host name together. This full check through the HA address needs Stratum CC 1.9.234 or later, where every node certificate also names the HA address. On older versions, connect to the node addresses as the box at the end of this section shows.

### 1. Core driver (ext/mysqli)

**`connect.php`**

```php
<?php

declare(strict_types=1);

const DB_HOST = '192.0.2.50';
const DB_PORT = 3306;
const DB_NAME = 'orders';
const DB_USER = 'orders_app';
const CA_FILE = '/etc/myapp/certs/orders-galera-ca.crt';

function connect(): mysqli
{
    mysqli_report(MYSQLI_REPORT_ERROR | MYSQLI_REPORT_STRICT);
    $password = getenv('DB_PASSWORD')
        ?: throw new RuntimeException('DB_PASSWORD is not set');

    $db = mysqli_init();
    $db->options(MYSQLI_OPT_CONNECT_TIMEOUT, 5);
    $db->options(MYSQLI_OPT_SSL_VERIFY_SERVER_CERT, true);
    $db->ssl_set(null, null, CA_FILE, null, null);
    $db->real_connect(
        DB_HOST,
        DB_USER,
        $password,
        DB_NAME,
        DB_PORT,
        null,
        MYSQLI_CLIENT_SSL,
    );
    return $db;
}

try {
    $db = connect();
    $node = $db->query('SELECT @@hostname')->fetch_row()[0];
    echo "Connected to $node\n";
    $db->close();
} catch (Throwable $e) {
    fwrite(STDERR, 'Database error: ' . $e->getMessage() . PHP_EOL);
    exit(1);
}
```

### 2. PDO with retry (pdo_mysql)

**`db.php`**

```php
<?php

declare(strict_types=1);

const DSN = 'mysql:host=192.0.2.50;port=3306;dbname=orders;charset=utf8mb4';
const DB_USER = 'orders_app';
const CA_FILE = '/etc/myapp/certs/orders-galera-ca.crt';
const TRANSIENT = [1213, 1205, 1047, 1290, 2006, 2013];
const MAX_ATTEMPTS = 5;
const MAX_DELAY = 8.0;

// PHP 8.4 adds Pdo\Mysql constants; PHP 8.5 deprecates PDO::MYSQL_ATTR_*.
function tlsOptions(): array
{
    if (defined('Pdo\Mysql::ATTR_SSL_CA')) {
        return [
            Pdo\Mysql::ATTR_SSL_CA => CA_FILE,
            Pdo\Mysql::ATTR_SSL_VERIFY_SERVER_CERT => true,
        ];
    }
    return [
        PDO::MYSQL_ATTR_SSL_CA => CA_FILE,
        PDO::MYSQL_ATTR_SSL_VERIFY_SERVER_CERT => true,
    ];
}

function connect(): PDO
{
    $password = getenv('DB_PASSWORD')
        ?: throw new RuntimeException('DB_PASSWORD is not set');
    $options = tlsOptions() + [
        PDO::ATTR_ERRMODE => PDO::ERRMODE_EXCEPTION,
        PDO::ATTR_TIMEOUT => 5,
    ];
    return new PDO(DSN, DB_USER, $password, $options);
}

function isTransient(PDOException $e): bool
{
    $code = (int) ($e->errorInfo[1] ?? $e->getCode());
    return in_array($code, TRANSIENT, true);
}

// Runs $work in one transaction, again on a transient error.
function withRetry(callable $work): mixed
{
    $delay = 0.5;
    for ($attempt = 1; ; $attempt++) {
        try {
            $pdo = connect();
            $pdo->beginTransaction();
            $result = $work($pdo);
            $pdo->commit();
            return $result;
        } catch (PDOException $e) {
            $pdo = null; // closing the connection rolls the transaction back
            if ($attempt >= MAX_ATTEMPTS || !isTransient($e)) {
                throw $e;
            }
            usleep((int) ($delay * 1_000_000));
            $delay = min($delay * 2, MAX_DELAY);
        }
    }
}
```

**`place-order.php`**

```php
<?php

declare(strict_types=1);

require __DIR__ . '/db.php';

// request_id has a unique index: if a retry repeats a commit that already
// happened, the insert fails with 1062 and the order is not stored twice.
function placeOrder(string $requestId, string $item): void
{
    try {
        withRetry(function (PDO $pdo) use ($requestId, $item): void {
            $pdo->prepare('INSERT INTO orders (request_id, item) VALUES (?, ?)')
                ->execute([$requestId, $item]);
        });
    } catch (PDOException $e) {
        if (($e->errorInfo[1] ?? 0) !== 1062) {
            throw $e;
        }
        // 1062: an earlier attempt stored the order, nothing more to do
    }
}
```

### 3. Framework: Laravel (.env + config/database.php)

**`.env`**

```dotenv
DB_CONNECTION=mysql
DB_HOST=192.0.2.50
DB_PORT=3306
DB_DATABASE=orders
DB_USERNAME=orders_app
# DB_PASSWORD comes from the environment, never from a committed file
MYSQL_ATTR_SSL_CA=/etc/myapp/certs/orders-galera-ca.crt
```

**`config/database.php`**

```php
'mysql' => [
    'driver' => 'mysql', // 'mariadb' on Laravel 11+ for MariaDB
    'host' => env('DB_HOST'),
    'port' => env('DB_PORT', '3306'),
    'database' => env('DB_DATABASE'),
    'username' => env('DB_USERNAME'),
    'password' => env('DB_PASSWORD'),
    'charset' => 'utf8mb4',
    'collation' => 'utf8mb4_unicode_ci',
    'options' => extension_loaded('pdo_mysql') ? [
        (defined('Pdo\Mysql::ATTR_SSL_CA')
            ? Pdo\Mysql::ATTR_SSL_CA
            : PDO::MYSQL_ATTR_SSL_CA) => env('MYSQL_ATTR_SSL_CA'),
        (defined('Pdo\Mysql::ATTR_SSL_VERIFY_SERVER_CERT')
            ? Pdo\Mysql::ATTR_SSL_VERIFY_SERVER_CERT
            : PDO::MYSQL_ATTR_SSL_VERIFY_SERVER_CERT) => true,
        PDO::ATTR_TIMEOUT => 5,
    ] : [],
],
```

Wrap writes in `DB::transaction($fn, 5)`: it runs the closure again after a deadlock. Keep the unique `request_id`, so a repeated write fails with 1062 instead of storing the order twice.

> [!NOTE]
> **Other ways to connect**
>
> Before Stratum CC 1.9.234 the node certificates do not name the HA address, and mysqlnd cannot verify it. Connect to the node addresses instead, with the same options. Laravel takes them as an array (`DB_HOST=192.0.2.11,192.0.2.12,192.0.2.13` with `'host' => explode(',', env('DB_HOST'))`), shuffles it and uses the first node that answers; use that in multi-writer mode only, because in single-writer mode it spreads writes over several nodes. The HA address with `ATTR_SSL_VERIFY_SERVER_CERT => false` is **not recommended**: the traffic is encrypted, but the server is not verified.

---

[All languages for Percona XtraDB Cluster and MariaDB Galera](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
