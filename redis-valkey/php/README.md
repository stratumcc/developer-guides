# Redis and Valkey: PHP phpredis, Predis and Laravel

From the [Stratum CC Developer Guide: Redis and Valkey](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use the phpredis extension 6.0 or later or Predis 2.x or 3.x. Both take the TLS options of PHP streams (`cafile`, `verify_peer_name`).

### 1. Core driver (phpredis (ext-redis 6.x))

**`connect.php`**

```php
<?php

declare(strict_types=1);

const HOST = '192.0.2.50'; // HA endpoint: always the current master
const PORT = 6379;
const CA_FILE = '/etc/myapp/certs/session-cache-ca.crt';

function connect(): Redis
{
    $redis = new Redis();
    $redis->connect('tls://' . HOST, PORT, 3.0, null, 0, 3.0, [
        'auth' => getenv('REDIS_PASSWORD'),
        'stream' => [
            'cafile' => CA_FILE,
            // Node certificates do not name the HA address:
            // the chain is checked, the host name is not.
            'verify_peer_name' => false,
        ],
    ]);
    return $redis;
}

try {
    $redis = connect();
    $redis->set('greeting', 'hello');
    echo $redis->get('greeting'), PHP_EOL;
} catch (RedisException $e) {
    fwrite(STDERR, 'Redis error: ' . $e->getMessage() . PHP_EOL);
    exit(1);
}
```

After a failover the proxies close the old connection; the next command raises a `RedisException`, and a new `connect()` reaches the new master.

### 2. Client library (predis/predis (Redis has no PDO driver))

PDO covers SQL databases only. Predis is the common pure-PHP client; it opens a new connection on the next command after a connection error.

**`store.php`**

```php
<?php

declare(strict_types=1);

use Predis\Client;
use Predis\Connection\ConnectionException;
use Predis\Response\ServerException;

require 'vendor/autoload.php';

const CA_FILE = '/etc/myapp/certs/session-cache-ca.crt';
const MAX_ATTEMPTS = 5;
const TRANSIENT = ['READONLY', 'LOADING', 'MASTERDOWN'];

function connect(): Client
{
    return new Client([
        'scheme' => 'tls',
        'host' => '192.0.2.50', // HA endpoint
        'port' => 6379,
        'password' => getenv('REDIS_PASSWORD'),
        'timeout' => 3,
        'read_write_timeout' => 3,
        'ssl' => ['cafile' => CA_FILE, 'verify_peer_name' => false],
    ]);
}

function isTransient(Throwable $e): bool
{
    if ($e instanceof ConnectionException) {
        return true;
    }
    return $e instanceof ServerException
        && in_array($e->getErrorType(), TRANSIENT, true);
}

function withRetry(callable $command): mixed
{
    $delay = 0.5;
    for ($attempt = 1; ; $attempt++) {
        try {
            return $command();
        } catch (Throwable $e) {
            if (!isTransient($e) || $attempt >= MAX_ATTEMPTS) {
                throw $e;
            }
        }
        usleep((int) ($delay * 1_000_000));
        $delay = min($delay * 2, 8.0);
    }
}

$client = connect();
$requestId = '7f3c9a1e'; // made once per business action
$first = withRetry(
    fn () => $client->set("req:$requestId", 'done', 'EX', 86400, 'NX'),
);
// Replication is asynchronous: wait up to 1 s for one replica.
$replicas = $client->executeRaw(['WAIT', '1', '1000']);
echo $first ? 'recorded' : 'already done', ", replicas: $replicas", PHP_EOL;
```

### 3. Framework: Laravel (.env and config/database.php)

With `REDIS_CLIENT=predis`, Laravel passes each connection array to Predis, so the Predis options of tier 2 work unchanged.

**`.env`**

```dotenv
REDIS_CLIENT=predis
REDIS_HOST=192.0.2.50
REDIS_PORT=6379
# REDIS_PASSWORD comes from the secret store of the server, never from Git
CACHE_STORE=redis
SESSION_DRIVER=redis
QUEUE_CONNECTION=redis
```

**`config/database.php`**

```php
<?php

$redis = fn (int $database) => [
    'scheme' => 'tls',
    'host' => env('REDIS_HOST', '192.0.2.50'), // HA endpoint
    'port' => env('REDIS_PORT', 6379),
    'password' => env('REDIS_PASSWORD'),
    'database' => $database,
    'timeout' => 3,
    'read_write_timeout' => 3,
    'ssl' => [
        'cafile' => '/etc/myapp/certs/session-cache-ca.crt',
        'verify_peer_name' => false, // the chain is still checked
    ],
];

return [
    // 'default' and 'connections' for SQL stay as they are.
    'redis' => [
        'client' => env('REDIS_CLIENT', 'predis'),
        'options' => ['prefix' => env('REDIS_PREFIX', 'myapp_')],
        'default' => $redis(0),
        'cache' => $redis(1),
    ],
];
```

**`routes/web.php`**

```php
<?php

use Illuminate\Support\Facades\Cache;
use Illuminate\Support\Facades\Route;

Route::get('/visits', fn () => ['visits' => Cache::increment('visits')]);
```

With phpredis in Laravel, keep the same keys and replace `'ssl'` with `'context' => ['stream' => ['cafile' => ..., 'verify_peer_name' => false]]`.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, Predis can ask the three Sentinels for the master: a list of Sentinel parameters (`'port' => 26379`, the same TLS and password keys) with `['replication' => 'sentinel', 'service' => 'stratum']`. phpredis offers `RedisSentinel::getMasterAddrByName()`. This is supported, but it is not the form this guide recommends.

---

[All languages for Redis and Valkey](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
