<?php

declare(strict_types=1);

const DB_HOST = '192.0.2.50';
const DB_PORT = 3306;
const DB_NAME = 'orders';
const DB_USER = 'orders_app';
const CA_FILE = '/etc/myapp/certs/orders-galera-ca.crt';

function connect(): mysqli
{
    mysqli_report(MYSQLI_REPORT_ERROR | MYSQLI_REPORT_STRICT);
    $password = getenv('DB_PASSWORD')
        ?: throw new RuntimeException('DB_PASSWORD is not set');

    $db = mysqli_init();
    $db->options(MYSQLI_OPT_CONNECT_TIMEOUT, 5);
    $db->options(MYSQLI_OPT_SSL_VERIFY_SERVER_CERT, true);
    $db->ssl_set(null, null, CA_FILE, null, null);
    $db->real_connect(
        DB_HOST,
        DB_USER,
        $password,
        DB_NAME,
        DB_PORT,
        null,
        MYSQLI_CLIENT_SSL,
    );
    return $db;
}

try {
    $db = connect();
    $node = $db->query('SELECT @@hostname')->fetch_row()[0];
    echo "Connected to $node\n";
    $db->close();
} catch (Throwable $e) {
    fwrite(STDERR, 'Database error: ' . $e->getMessage() . PHP_EOL);
    exit(1);
}
