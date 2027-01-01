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
