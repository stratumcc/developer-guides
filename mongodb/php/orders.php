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
