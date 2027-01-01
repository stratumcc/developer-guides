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
