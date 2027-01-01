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
