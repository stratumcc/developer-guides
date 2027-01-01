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
