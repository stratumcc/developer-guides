<?php

const DB_SERVER = 'tcp:192.0.2.50,1433'; // Stratum HA address
const DB_NAME = 'erp';
const DB_USER = 'erp_app';

function sqlsrvFailure(string $action): RuntimeException
{
    $messages = array_column(sqlsrv_errors() ?? [], 'message');
    return new RuntimeException($action . ': ' . implode('; ', $messages));
}

function connect()
{
    $password = getenv('DB_PASSWORD');
    if ($password === false) {
        throw new RuntimeException('DB_PASSWORD is not set');
    }
    $conn = sqlsrv_connect(DB_SERVER, [
        'Driver' => 'ODBC Driver 18 for SQL Server',
        'Database' => DB_NAME,
        'UID' => DB_USER,
        'PWD' => $password,
        'Encrypt' => 'strict',
        'TrustServerCertificate' => false,
        'LoginTimeout' => 5,
        'APP' => 'erp-web',
    ]);
    if ($conn === false) {
        throw sqlsrvFailure('connect');
    }
    return $conn;
}

try {
    $conn = connect();
    $sql = 'SELECT name FROM dbo.customers WHERE id = ?';
    $stmt = sqlsrv_query($conn, $sql, [42]);
    if ($stmt === false) {
        throw sqlsrvFailure('query');
    }
    $row = sqlsrv_fetch_array($stmt, SQLSRV_FETCH_ASSOC);
    echo $row['name'] ?? 'not found', PHP_EOL;
    sqlsrv_free_stmt($stmt);
    sqlsrv_close($conn);
} catch (RuntimeException $e) {
    fwrite(STDERR, $e->getMessage() . PHP_EOL);
    exit(1);
}
