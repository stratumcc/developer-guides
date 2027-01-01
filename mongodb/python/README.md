# MongoDB and Percona Server for MongoDB: Python PyMongo and Django

From the [Stratum CC Developer Guide: MongoDB and Percona Server for MongoDB](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use PyMongo 4.x. For asyncio code (FastAPI, for example) its `AsyncMongoClient` takes the same arguments and replaces Motor, which is deprecated. Passing `username` and `password` as arguments avoids URL-encoding; if you build a URI instead, encode the password with `urllib.parse.quote_plus`.

### 1. Core driver (pymongo)

**`db.py`**

```python
import os
import sys

from pymongo import MongoClient
from pymongo.errors import PyMongoError

HOST = "192.0.2.50"  # HA endpoint: the proxies route to the primary
CA_FILE = "/etc/myapp/certs/catalog-mongo-ca.crt"


def connect(**extra):
    return MongoClient(
        HOST,
        27017,
        directConnection=True,
        username="catalog_app",
        password=os.environ["DB_PASSWORD"],
        authSource="admin",
        tls=True,
        tlsCAFile=CA_FILE,
        # Node certificates do not name the HA address: chain only.
        tlsAllowInvalidHostnames=True,
        w="majority",
        retryWrites=True,
        connectTimeoutMS=5000,
        serverSelectionTimeoutMS=15000,
        **extra,
    )


def main():
    try:
        with connect() as client:
            print(client.catalog.products.find_one({"sku": "A-100"}))
    except PyMongoError as err:
        sys.exit(f"MongoDB error: {err}")


if __name__ == "__main__":
    main()
```

### 2. Connection pool and retry helper (pymongo)

There is no SQLAlchemy dialect for MongoDB; `MongoClient` is the pool. Create one per process with `connect()` from tier 1 and share it.

**`orders.py`**

```python
import time

from pymongo.errors import AutoReconnect, OperationFailure

from db import connect

TRANSIENT_CODES = {10107, 189, 11602}
MAX_ATTEMPTS = 5

client = connect(maxPoolSize=50, minPoolSize=5, maxIdleTimeMS=600_000)
orders = client.catalog.orders


def is_transient(err):
    # AutoReconnect covers network errors and "not primary" replies.
    if isinstance(err, AutoReconnect):
        return True
    return isinstance(err, OperationFailure) and err.code in TRANSIENT_CODES


def with_retry(op):
    """The driver retries a write once; an election can last longer."""
    delay = 0.5
    for attempt in range(1, MAX_ATTEMPTS + 1):
        try:
            return op()
        except Exception as err:
            if attempt == MAX_ATTEMPTS or not is_transient(err):
                raise
            time.sleep(delay)
            delay = min(delay * 2, 8)


def place_order(order_key, sku):
    # The caller makes order_key, so a repeat finds the existing order.
    return with_retry(
        lambda: orders.update_one(
            {"_id": order_key},
            {"$setOnInsert": {"sku": sku, "qty": 1}},
            upsert=True,
        )
    )
```

For a multi-document change use `session.with_transaction(callback)` inside `with client.start_session() as session:`; it retries the callback by itself. The async form is `async with client.start_session()` and `await session.with_transaction(...)`.

### 3. Framework: Django (django-mongodb-backend)

**`settings.py`**

```python
import os

DATABASES = {
    "default": {
        "ENGINE": "django_mongodb_backend",
        "HOST": "mongodb://192.0.2.50:27017/",
        "NAME": "catalog",
        "USER": "catalog_app",
        "PASSWORD": os.environ["DB_PASSWORD"],
        "OPTIONS": {
            "directConnection": True,
            "authSource": "admin",
            "tls": True,
            "tlsCAFile": "/etc/myapp/certs/catalog-mongo-ca.crt",
            "tlsAllowInvalidHostnames": True,
            "w": "majority",
            "retryWrites": True,
            "connectTimeoutMS": 5000,
            "serverSelectionTimeoutMS": 15000,
        },
    },
}
DEFAULT_AUTO_FIELD = "django_mongodb_backend.fields.ObjectIdAutoField"
```

`OPTIONS` takes any `MongoClient` argument. Start a new project from the backend's project template; older releases built this dictionary with `django_mongodb_backend.parse_uri()`.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, pass the member list and the set name, and leave the host name check on: `MongoClient(["192.0.2.11", "192.0.2.12", "192.0.2.13"], replicaSet="catalog-mongo", ...)`. The driver then finds the primary and follows elections itself. This works and Stratum's console names it a good choice for drivers that support it; this guide uses the HA endpoint as its one default.

---

[All languages for MongoDB and Percona Server for MongoDB](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
