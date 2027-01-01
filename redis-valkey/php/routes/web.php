<?php

use Illuminate\Support\Facades\Cache;
use Illuminate\Support\Facades\Route;

Route::get('/visits', fn () => ['visits' => Cache::increment('visits')]);
