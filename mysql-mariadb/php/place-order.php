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
