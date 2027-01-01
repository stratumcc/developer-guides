<?php

declare(strict_types=1);

const HOST = '192.0.2.50'; // HA endpoint
const CA_FILE = '/etc/myapp/certs/billing-pg-ca.crt';

// A libpq value with spaces or quotes in it must be quoted.
function quoteValue(string $value): string
{
    return "'" . addcslashes($value, "'\\") . "'";
}

$password = getenv('DB_PASSWORD');
if ($password === false) {
    fwrite(STDERR, "DB_PASSWORD is not set\n");
    exit(1);
}

$db = pg_connect(implode(' ', [
    'host=' . HOST . ' port=5432 dbname=billing user=billing_app',
    'password=' . quoteValue($password),
    // The certificate names the node, not the HA address: check the chain.
    'sslmode=verify-ca sslrootcert=' . CA_FILE,
    'connect_timeout=5',
]));
if ($db === false) {
    fwrite(STDERR, "Cannot connect to PostgreSQL\n");
    exit(1);
}

$result = pg_query($db, 'SELECT inet_server_addr(), pg_is_in_recovery()');
if ($result === false) {
    fwrite(STDERR, pg_last_error($db) . "\n");
    exit(1);
}
[$node, $standby] = pg_fetch_row($result);
echo "Connected to {$node} (standby: {$standby})\n";
pg_close($db);
