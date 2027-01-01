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
