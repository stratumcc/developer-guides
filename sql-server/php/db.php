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
