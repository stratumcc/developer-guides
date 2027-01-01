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
