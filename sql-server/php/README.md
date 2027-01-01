# Microsoft SQL Server: PHP sqlsrv, PDO_SQLSRV and Laravel

From the [Stratum CC Developer Guide: Microsoft SQL Server](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Both extensions come from Microsoft's msphpsql package (5.12 or later) and run on top of ODBC Driver 18 for SQL Server, which provides `Encrypt=strict` and reads the CA from the OS trust store.

### 1. Core driver (sqlsrv)

**`connect.php`**

```php
<?php

const DB_SERVER = 'tcp:192.0.2.50,1433'; // Stratum HA address
const DB_NAME = 'erp';
const DB_USER = 'erp_app';

function sqlsrvFailure(string $action): RuntimeException
{
    $messages = array_column(sqlsrv_errors() ?? [], 'message');
    return new RuntimeException($action . ': ' . implode('; ', $messages));
}

function connect()
{
    $password = getenv('DB_PASSWORD');
    if ($password === false) {
        throw new RuntimeException('DB_PASSWORD is not set');
    }
    $conn = sqlsrv_connect(DB_SERVER, [
        'Driver' => 'ODBC Driver 18 for SQL Server',
        'Database' => DB_NAME,
        'UID' => DB_USER,
        'PWD' => $password,
        'Encrypt' => 'strict',
        'TrustServerCertificate' => false,
        'LoginTimeout' => 5,
        'APP' => 'erp-web',
    ]);
    if ($conn === false) {
        throw sqlsrvFailure('connect');
    }
    return $conn;
}

try {
    $conn = connect();
    $sql = 'SELECT name FROM dbo.customers WHERE id = ?';
    $stmt = sqlsrv_query($conn, $sql, [42]);
    if ($stmt === false) {
        throw sqlsrvFailure('query');
    }
    $row = sqlsrv_fetch_array($stmt, SQLSRV_FETCH_ASSOC);
    echo $row['name'] ?? 'not found', PHP_EOL;
    sqlsrv_free_stmt($stmt);
    sqlsrv_close($conn);
} catch (RuntimeException $e) {
    fwrite(STDERR, $e->getMessage() . PHP_EOL);
    exit(1);
}
```

### 2. PDO (pdo_sqlsrv)

**`db.php`**

```php
<?php

const DB_DSN = 'sqlsrv:Server=tcp:192.0.2.50,1433;Database=erp'
    . ';Driver={ODBC Driver 18 for SQL Server}'
    . ';Encrypt=strict;TrustServerCertificate=no;LoginTimeout=5';
const DB_USER = 'erp_app';
const TRANSIENT_CODES = [
    233, 596, 976, 978, 983, 1205, 3906, 4060, 10053, 10054,
];
const MAX_ATTEMPTS = 5;

function connect(): PDO
{
    return new PDO(DB_DSN, DB_USER, getenv('DB_PASSWORD'), [
        PDO::ATTR_ERRMODE => PDO::ERRMODE_EXCEPTION,
    ]);
}

function isTransient(PDOException $e): bool
{
    $state = (string) $e->getCode(); // SQLSTATE
    // errorInfo can hold several records, each with an error number.
    $numbers = array_filter($e->errorInfo ?? [], 'is_int');
    return array_intersect($numbers, TRANSIENT_CODES) !== []
        || str_starts_with($state, '08')
        || $state === 'HYT00';
}

function withRetry(callable $work): mixed
{
    $delay = 0.5;
    for ($attempt = 1; ; $attempt++) {
        try {
            $pdo = connect(); // a new connection finds the new primary
            $pdo->beginTransaction();
            $result = $work($pdo);
            $pdo->commit();
            return $result;
        } catch (PDOException $e) {
            if (!isTransient($e) || $attempt >= MAX_ATTEMPTS) {
                throw $e;
            }
            usleep((int) ($delay * 1_000_000));
            $delay = min($delay * 2, 8);
        }
    }
}

function addOrder(string $orderKey, string $total): void
{
    withRetry(function (PDO $pdo) use ($orderKey, $total): void {
        $stmt = $pdo->prepare(
            'IF NOT EXISTS (SELECT 1 FROM dbo.orders WHERE order_key = ?)'
            . ' INSERT INTO dbo.orders (order_key, total) VALUES (?, ?)'
        );
        $stmt->execute([$orderKey, $orderKey, $total]);
    });
}
```

`errorInfo` holds a SQLSTATE, an error number and a message for each diagnostic record (a session ended by the server reports `596` in the second one); SQLSTATE class `08` means the link dropped and `HYT00` is a timeout. A PDO object dropped with an open transaction rolls it back.

### 3. Framework: Laravel (.env, config/database.php)

**`.env`**

```dotenv
DB_CONNECTION=sqlsrv
DB_HOST=192.0.2.50
DB_PORT=1433
DB_DATABASE=erp
DB_USERNAME=erp_app
# DB_PASSWORD comes from the environment or secret store, not from this file
```

**`config/database.php`**

```php
'sqlsrv' => [
    'driver' => 'sqlsrv',
    'host' => env('DB_HOST'),
    'port' => env('DB_PORT', '1433'),
    'database' => env('DB_DATABASE'),
    'username' => env('DB_USERNAME'),
    'password' => env('DB_PASSWORD'),
    'charset' => 'utf8',
    'prefix' => '',
    'encrypt' => 'strict',
    'trust_server_certificate' => 'no',
    'login_timeout' => 5,
],
```

Laravel passes `encrypt`, `trust_server_certificate` and `login_timeout` to the driver as `Encrypt`, `TrustServerCertificate` and `LoginTimeout`. Give the options as strings: a PHP `false` becomes an empty value in the DSN. `DB::transaction($fn, 3)` retries deadlocks only; use the `withRetry` pattern for failover errors.

> [!NOTE]
> **Other ways to connect**
>
> Connecting to a node directly is supported, but it is not the default in this guide. Consider it only when the cluster has no HA endpoint: connect to the current primary's own address (`tcp:192.0.2.11,1433`) with the same settings, then change the address after every switchover or failover. Reports can read from a secondary's own address with `'ApplicationIntent' => 'ReadOnly'`.

---

[All languages for Microsoft SQL Server](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
