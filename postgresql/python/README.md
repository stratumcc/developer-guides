# PostgreSQL: Python psycopg 3, SQLAlchemy and Django

From the [Stratum CC Developer Guide: PostgreSQL](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use psycopg 3 (`psycopg[binary]`). psycopg passes the connection string to libpq, so every libpq keyword works.

### 1. Core driver (psycopg)

**`connect.py`**

```python
import os
import sys

import psycopg

CA_FILE = "/etc/myapp/certs/billing-pg-ca.crt"
CONNINFO = (
    "host=192.0.2.50 port=5432 "  # HA endpoint
    "dbname=billing user=billing_app "
    f"sslmode=verify-ca sslrootcert={CA_FILE} "
    "connect_timeout=5"
)


def connect() -> psycopg.Connection:
    return psycopg.connect(CONNINFO, password=os.environ["DB_PASSWORD"])


def main() -> int:
    try:
        with connect() as conn:
            node, standby = conn.execute(
                "SELECT inet_server_addr(), pg_is_in_recovery()"
            ).fetchone()
    except psycopg.Error as err:
        print(f"Connection failed: {err}", file=sys.stderr)
        return 1
    print(f"Connected to {node} (standby: {standby})")
    return 0


if __name__ == "__main__":
    sys.exit(main())
```

`verify-ca` checks the chain against the cluster CA; the node certificates do not name the HA address.

### 2. SQLAlchemy 2.0 with a retry helper (postgresql+psycopg)

**`database.py`**

```python
import os
import time

from sqlalchemy import URL, create_engine, text
from sqlalchemy.exc import DBAPIError

CA_FILE = "/etc/myapp/certs/billing-pg-ca.crt"
TRANSIENT = {"57P01", "57P02", "57P03", "25006", "40001", "40P01"}
MAX_ATTEMPTS = 5

engine = create_engine(
    URL.create(
        "postgresql+psycopg",
        username="billing_app",
        password=os.environ["DB_PASSWORD"],
        database="billing",
    ),
    connect_args={
        "host": "192.0.2.50",
        "port": "5432",
        "sslmode": "verify-ca",
        "sslrootcert": CA_FILE,
        "connect_timeout": 5,
    },
    pool_size=10,
    max_overflow=10,
    pool_pre_ping=True,  # test a connection before each checkout
    pool_recycle=300,  # replace connections after five minutes
)


def sqlstate(err: DBAPIError) -> str:
    return getattr(err.orig, "sqlstate", None) or ""


def is_transient(err: DBAPIError) -> bool:
    state = sqlstate(err)
    return (
        err.connection_invalidated
        or state.startswith("08")
        or state in TRANSIENT
    )


def with_retry(work):
    delay = 0.5
    for attempt in range(1, MAX_ATTEMPTS + 1):
        try:
            with engine.begin() as conn:
                return work(conn)
        except DBAPIError as err:
            if not is_transient(err) or attempt == MAX_ATTEMPTS:
                raise
            if sqlstate(err) == "25006":
                engine.dispose()  # pooled connections point at a replica
            time.sleep(delay)
            delay = min(delay * 2, 8)


INSERT_PAYMENT = text(
    "INSERT INTO payments (idempotency_key, amount) VALUES (:key, :amount) "
    "ON CONFLICT (idempotency_key) DO NOTHING"
)

if __name__ == "__main__":
    payment = {"key": "ord-1001", "amount": 2500}
    with_retry(lambda conn: conn.execute(INSERT_PAYMENT, payment))
```

SQLAlchemy wraps driver errors, so the SQLSTATE comes from `err.orig.sqlstate`. Without SQLAlchemy, `psycopg_pool.ConnectionPool` (3.2 or later) takes the same `CONNINFO`, with `check=ConnectionPool.check_connection` and `max_lifetime=300`.

### 3. Framework: Django (settings.py)

**`settings.py`** (fragment: merge it into your file)

```python
import os

DATABASES = {
    "default": {
        "ENGINE": "django.db.backends.postgresql",
        "HOST": "192.0.2.50",
        "PORT": "5432",
        "NAME": "billing",
        "USER": "billing_app",
        "PASSWORD": os.environ["DB_PASSWORD"],
        "CONN_MAX_AGE": 300,  # reuse connections for up to five minutes
        "CONN_HEALTH_CHECKS": True,  # test a reused connection first
        "OPTIONS": {
            "sslmode": "verify-ca",
            "sslrootcert": "/etc/myapp/certs/billing-pg-ca.crt",
            "connect_timeout": 5,
        },
    }
}
```

**`payments/views.py`**

```python
from django.db import transaction
from django.http import HttpRequest, HttpResponse
from django.views.decorators.http import require_POST

from .models import Payment


@require_POST
def create_payment(request: HttpRequest) -> HttpResponse:
    with transaction.atomic():
        Payment.objects.get_or_create(
            idempotency_key=request.POST["key"],
            defaults={"amount": int(request.POST["amount"])},
        )
    return HttpResponse(status=201)
```

Django passes `HOST` and `OPTIONS` to libpq unchanged; `CONN_HEALTH_CHECKS` needs Django 4.1 or later. To retry, catch `django.db.DatabaseError` around the whole `atomic()` block and read the SQLSTATE from `err.__cause__.sqlstate`.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, libpq picks the primary from a list of nodes: `host=192.0.2.11,192.0.2.12,192.0.2.13 target_session_attrs=read-write sslmode=verify-full`. The same keys work in SQLAlchemy `connect_args` and Django `OPTIONS`.

---

[All languages for PostgreSQL](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
