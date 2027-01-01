<?php

namespace App\Services;

use App\Models\Payment;
use Illuminate\Database\DetectsLostConnections;
use Illuminate\Support\Facades\DB;
use Throwable;

class PaymentService
{
    use DetectsLostConnections;

    private const TRANSIENT = [
        '57P01', '57P02', '57P03', '25006', '40001', '40P01',
    ];

    public function record(string $key, int $amount): Payment
    {
        // Five attempts: waits of 0.5 s, 1 s, 2 s and 4 s between them.
        return retry([500, 1000, 2000, 4000], fn () => DB::transaction(
            fn () => Payment::firstOrCreate(
                ['idempotency_key' => $key],
                ['amount' => $amount],
            ),
        ), 0, function (Throwable $e): bool {
            if (!$this->isTransient($e)) {
                return false;
            }
            DB::reconnect(); // a new connection reaches the current primary

            return true;
        });
    }

    private function isTransient(Throwable $e): bool
    {
        // A session lost mid-query reports HY000: Laravel knows the texts.
        if ($this->causedByLostConnection($e)) {
            return true;
        }
        preg_match('/SQLSTATE\[(\w{5})\]/', $e->getMessage(), $m);
        $state = $m[1] ?? '';

        return str_starts_with($state, '08')
            || in_array($state, self::TRANSIENT, true);
    }
}
