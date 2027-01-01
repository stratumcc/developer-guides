# PostgreSQL: PHP pgsql extension, PDO pgsql and Laravel

From the [Stratum CC Developer Guide: PostgreSQL](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Both PHP drivers hand the connection string to libpq, so every libpq keyword works. Use PHP 8.1 or later.

### 1. Core driver (ext-pgsql)

**`connect.php`**

```php
<?php

declare(strict_types=1);

const HOST = '192.0.2.50'; // HA endpoint
const CA_FILE = '/etc/myapp/certs/billing-pg-ca.crt';

// A libpq value with spaces or quotes in it must be quoted.
function quoteValue(string $value): string
{
    return "'" . addcslashes($value, "'\\") . "'";
}

$password = getenv('DB_PASSWORD');
if ($password === false) {
    fwrite(STDERR, "DB_PASSWORD is not set\n");
    exit(1);
}

$db = pg_connect(implode(' ', [
    'host=' . HOST . ' port=5432 dbname=billing user=billing_app',
    'password=' . quoteValue($password),
    // The certificate names the node, not the HA address: check the chain.
    'sslmode=verify-ca sslrootcert=' . CA_FILE,
    'connect_timeout=5',
]));
if ($db === false) {
    fwrite(STDERR, "Cannot connect to PostgreSQL\n");
    exit(1);
}

$result = pg_query($db, 'SELECT inet_server_addr(), pg_is_in_recovery()');
if ($result === false) {
    fwrite(STDERR, pg_last_error($db) . "\n");
    exit(1);
}
[$node, $standby] = pg_fetch_row($result);
echo "Connected to {$node} (standby: {$standby})\n";
pg_close($db);
```

`inet_server_addr()` shows which node the endpoint chose: always the primary.

### 2. PDO with a retry helper (pdo_pgsql)

**`db.php`**

```php
<?php

declare(strict_types=1);

const CA_FILE = '/etc/myapp/certs/billing-pg-ca.crt';
const DSN = 'pgsql:host=192.0.2.50;port=5432;dbname=billing;'
    . 'sslmode=verify-ca;sslrootcert=' . CA_FILE . ';connect_timeout=5';
const TRANSIENT = ['57P01', '57P02', '57P03', '25006', '40001', '40P01'];
const LOST_SESSION = '/terminating connection|server closed the connection'
    . '|connection has been closed|no connection to the server/i';
const MAX_ATTEMPTS = 5;

function connect(): PDO
{
    return new PDO(DSN, 'billing_app', (string) getenv('DB_PASSWORD'), [
        PDO::ATTR_ERRMODE => PDO::ERRMODE_EXCEPTION,
    ]);
}

function isTransient(PDOException $e): bool
{
    preg_match('/SQLSTATE\[(\w{5})\]/', $e->getMessage(), $m);
    $state = $m[1] ?? '';
    // A session lost mid-query reports HY000; only the text says why.
    $lost = $state === 'HY000'
        && preg_match(LOST_SESSION, $e->getMessage()) === 1;

    return $lost || str_starts_with($state, '08')
        || in_array($state, TRANSIENT, true);
}

function withRetry(callable $work): mixed
{
    $delay = 0.5;
    for ($attempt = 1; ; $attempt++) {
        try {
            $db = connect(); // a new connection finds the current primary
            $db->beginTransaction();
            $result = $work($db);
            $db->commit();

            return $result;
        } catch (PDOException $e) {
            if (!isTransient($e) || $attempt === MAX_ATTEMPTS) {
                throw $e;
            }
            usleep((int) ($delay * 1_000_000));
            $delay = min($delay * 2, 8.0);
        }
    }
}

withRetry(function (PDO $db): void {
    $insert = $db->prepare(
        'INSERT INTO payments (idempotency_key, amount) VALUES (?, ?)
         ON CONFLICT (idempotency_key) DO NOTHING'
    );
    $insert->execute(['ord-1001', 2500]);
});
```

Each attempt opens a new connection, which the endpoint sends to the current primary. The `ON CONFLICT` clause makes the write safe to repeat.

### 3. Framework: Laravel (.env + config/database.php)

**`.env`**

```dotenv
DB_CONNECTION=pgsql
DB_HOST=192.0.2.50
DB_PORT=5432
DB_DATABASE=billing
DB_USERNAME=billing_app
# DB_PASSWORD comes from the server environment, not from this file
DB_SSLMODE=verify-ca
DB_SSLROOTCERT=/etc/myapp/certs/billing-pg-ca.crt
```

**`config/database.php`** (fragment: merge it into your file)

```php
'pgsql' => [
    'driver' => 'pgsql',
    'host' => env('DB_HOST'),
    'port' => env('DB_PORT', '5432'),
    'database' => env('DB_DATABASE'),
    'username' => env('DB_USERNAME'),
    'password' => env('DB_PASSWORD'),
    'charset' => 'utf8',
    'prefix' => '',
    'search_path' => 'public',
    'sslmode' => env('DB_SSLMODE', 'verify-ca'),
    'sslrootcert' => env('DB_SSLROOTCERT'),
],
```

**`app/Services/PaymentService.php`**

```php
<?php

namespace App\Services;

use App\Models\Payment;
use Illuminate\Database\DetectsLostConnections;
use Illuminate\Support\Facades\DB;
use Throwable;

class PaymentService
{
    use DetectsLostConnections;

    private const TRANSIENT = [
        '57P01', '57P02', '57P03', '25006', '40001', '40P01',
    ];

    public function record(string $key, int $amount): Payment
    {
        // Five attempts: waits of 0.5 s, 1 s, 2 s and 4 s between them.
        return retry([500, 1000, 2000, 4000], fn () => DB::transaction(
            fn () => Payment::firstOrCreate(
                ['idempotency_key' => $key],
                ['amount' => $amount],
            ),
        ), 0, function (Throwable $e): bool {
            if (!$this->isTransient($e)) {
                return false;
            }
            DB::reconnect(); // a new connection reaches the current primary

            return true;
        });
    }

    private function isTransient(Throwable $e): bool
    {
        // A session lost mid-query reports HY000: Laravel knows the texts.
        if ($this->causedByLostConnection($e)) {
            return true;
        }
        preg_match('/SQLSTATE\[(\w{5})\]/', $e->getMessage(), $m);
        $state = $m[1] ?? '';

        return str_starts_with($state, '08')
            || in_array($state, self::TRANSIENT, true);
    }
}
```

Laravel's `retry()` takes the list of waits in milliseconds and calls the last closure to decide whether to try again.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, libpq can pick the primary from a list of nodes: `host=192.0.2.11,192.0.2.12,192.0.2.13 target_session_attrs=read-write sslmode=verify-full`. This works with ext-pgsql and PDO. Laravel has no `target_session_attrs` key, so there it has to come from the `PGTARGETSESSIONATTRS` environment variable of the PHP process; without it libpq keeps the first node that answers, which can be a replica.

---

[All languages for PostgreSQL](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
