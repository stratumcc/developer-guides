<?php

declare(strict_types=1);

use MongoDB\Driver\Manager;
use MongoDB\Driver\Query;

require __DIR__ . '/config.php';

function connect(): Manager
{
    return new Manager(MONGO_URI, mongoOptions());
}

try {
    $manager = connect();
    $query = new Query(['sku' => 'A-100'], ['limit' => 1]);
    foreach ($manager->executeQuery('catalog.products', $query) as $product) {
        echo $product->sku, ': ', $product->qty, PHP_EOL;
    }
} catch (Exception $e) {
    fwrite(STDERR, 'MongoDB error: ' . $e->getMessage() . PHP_EOL);
    exit(1);
}
