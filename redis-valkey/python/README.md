# Redis and Valkey: Python redis-py and Django

From the [Stratum CC Developer Guide: Redis and Valkey](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use redis-py 6 or later (host name checking is on by default, and `ssl_check_hostname=False` turns only that check off). Django 4.0 or later has a built-in Redis cache.

### 1. Core driver (redis (redis-py))

**`connect.py`**

```python
import os
import sys

import redis

HOST = "192.0.2.50"  # HA endpoint: always the current master
PORT = 6379
CA_FILE = "/etc/myapp/certs/session-cache-ca.crt"


def connect():
    return redis.Redis(
        host=HOST,
        port=PORT,
        password=os.environ["REDIS_PASSWORD"],
        ssl=True,
        ssl_ca_certs=CA_FILE,
        # Node certificates do not name the HA address: the chain is
        # still checked (ssl_cert_reqs="required"), the host name is not.
        ssl_check_hostname=False,
        socket_connect_timeout=3,
        socket_timeout=3,
    )


def main():
    try:
        client = connect()
        client.set("greeting", "hello")
        print(client.get("greeting").decode())
    except redis.RedisError as error:
        print(f"Redis error: {error}", file=sys.stderr)
        sys.exit(1)


if __name__ == "__main__":
    main()
```

For asyncio (FastAPI and similar), `redis.asyncio.Redis` takes the same arguments.

### 2. Retries and idempotent writes (redis-py, with_retry())

**`store.py`**

```python
import time

from redis import exceptions

from connect import connect

MAX_ATTEMPTS = 5
TRANSIENT = (
    exceptions.ConnectionError,  # includes LOADING (BusyLoadingError)
    exceptions.TimeoutError,
    exceptions.ReadOnlyError,
    exceptions.MasterDownError,
)

client = connect()  # one client per process; it keeps a connection pool


def is_transient(error):
    return isinstance(error, TRANSIENT)


def with_retry(command):
    delay = 0.5
    for attempt in range(1, MAX_ATTEMPTS + 1):
        try:
            return command()
        except exceptions.RedisError as error:
            if not is_transient(error) or attempt == MAX_ATTEMPTS:
                raise
        time.sleep(delay)
        delay = min(delay * 2, 8)


def record_once(request_id):
    """Return True the first time a request ID is seen, False on a repeat."""
    key = f"req:{request_id}"
    first = with_retry(lambda: client.set(key, "done", nx=True, ex=86400))
    # Replication is asynchronous: wait up to 1 s for one replica.
    if client.wait(1, 1000) < 1:
        print(f"{key} is not on a replica yet")
    return bool(first)
```

### 3. Framework: Django (built-in RedisCache (CACHES and sessions))

Django's built-in `RedisCache` passes `OPTIONS` to the redis-py connection pool, so the TLS options of tier 1 work there.

**`settings.py`**

```python
import os

CACHES = {
    "default": {
        "BACKEND": "django.core.cache.backends.redis.RedisCache",
        "LOCATION": "rediss://192.0.2.50:6379/0",  # HA endpoint, TLS
        "OPTIONS": {
            "password": os.environ["REDIS_PASSWORD"],
            "ssl_ca_certs": "/etc/myapp/certs/session-cache-ca.crt",
            "ssl_check_hostname": False,  # the chain is still checked
            "socket_connect_timeout": 3,
            "socket_timeout": 3,
        },
    }
}
SESSION_ENGINE = "django.contrib.sessions.backends.cache"
```

**`views.py`**

```python
from django.core.cache import cache
from django.http import JsonResponse


def visits(request):
    cache.add("visits", 0, timeout=None)  # create the counter once
    return JsonResponse({"visits": cache.incr("visits")})
```

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, `redis.sentinel.Sentinel` asks the three Sentinels (port 26379) for the master: `Sentinel(sentinels, sentinel_kwargs=settings, **settings).master_for("stratum")`, with the TLS settings of tier 1 and the host name check left on. For Django, django-redis provides a `SentinelClient`.

---

[All languages for Redis and Valkey](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
