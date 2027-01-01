# Percona XtraDB Cluster and MariaDB Galera: Python PyMySQL, mysqlclient, SQLAlchemy and Django

From the [Stratum CC Developer Guide: Percona XtraDB Cluster and MariaDB Galera](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


PyMySQL 1.1 (pure Python) supports a CA-only check through `ssl_verify_cert` without `ssl_verify_identity`. mysqlclient 2.2, which Django uses, takes `ssl_mode`; see the note in tier 3 about the client library it is built against.

### 1. Core driver (PyMySQL)

**`connect.py`**

```python
import os
import sys

import pymysql

DB_HOST = "192.0.2.50"
DB_NAME = "orders"
DB_USER = "orders_app"
CA_FILE = "/etc/myapp/certs/orders-galera-ca.crt"


def connect():
    return pymysql.connect(
        host=DB_HOST,
        port=3306,
        database=DB_NAME,
        user=DB_USER,
        password=os.environ["DB_PASSWORD"],
        # The HA address is not in the node certificates: chain check only.
        ssl_ca=CA_FILE,
        ssl_verify_cert=True,
        connect_timeout=5,
        read_timeout=30,
        write_timeout=30,
    )


def main():
    try:
        with connect() as conn, conn.cursor() as cur:
            cur.execute("SELECT @@hostname")
            print("Connected to", cur.fetchone()[0])
    except pymysql.MySQLError as e:
        sys.exit(f"Database error: {e}")


if __name__ == "__main__":
    main()
```

A long running service takes connections from a pool (tier 2) instead of opening one per transaction.

### 2. SQLAlchemy with retry (mysql+pymysql)

**`db.py`**

```python
import os
import time

from sqlalchemy import create_engine, text
from sqlalchemy.engine import URL
from sqlalchemy.exc import DBAPIError

CA_FILE = "/etc/myapp/certs/orders-galera-ca.crt"
TRANSIENT = {1213, 1205, 1047, 1290, 2006, 2013}
MAX_ATTEMPTS = 5
MAX_DELAY = 8.0

engine = create_engine(
    URL.create(
        "mysql+pymysql",
        host="192.0.2.50",
        port=3306,
        database="orders",
        username="orders_app",
        password=os.environ["DB_PASSWORD"],
    ),
    connect_args={
        # The CA is verified; the host name is not (HA address).
        "ssl": {"ca": CA_FILE, "check_hostname": False},
        "connect_timeout": 5,
    },
    pool_size=10,
    pool_recycle=1800,
    pool_pre_ping=True,  # drop dead connections after a failover
)


def is_transient(err):
    args = getattr(err.orig, "args", None)
    return bool(args) and args[0] in TRANSIENT


def with_retry(work):
    """Run work(conn) in one transaction, again on a transient error."""
    delay = 0.5
    for attempt in range(1, MAX_ATTEMPTS + 1):
        try:
            with engine.begin() as conn:
                return work(conn)
        except DBAPIError as err:
            if attempt == MAX_ATTEMPTS or not is_transient(err):
                raise
            time.sleep(delay)
            delay = min(delay * 2, MAX_DELAY)


def place_order(request_id, item):
    # request_id has a unique index: if a retry repeats a commit that
    # already happened, the insert fails with 1062 instead of a copy.
    def insert(conn):
        conn.execute(
            text("INSERT INTO orders (request_id, item) VALUES (:rid, :item)"),
            {"rid": request_id, "item": item},
        )

    with_retry(insert)
```

### 3. Framework: Django (settings.py)

**`settings.py`**

```python
import os

DATABASES = {
    "default": {
        "ENGINE": "django.db.backends.mysql",  # uses mysqlclient
        "HOST": "192.0.2.50",
        "PORT": "3306",
        "NAME": "orders",
        "USER": "orders_app",
        "PASSWORD": os.environ["DB_PASSWORD"],
        "CONN_MAX_AGE": 60,
        "CONN_HEALTH_CHECKS": True,
        "OPTIONS": {
            "ssl_mode": "VERIFY_CA",
            "ssl": {"ca": "/etc/myapp/certs/orders-galera-ca.crt"},
            "connect_timeout": 5,
            "charset": "utf8mb4",
        },
    }
}
```

mysqlclient built against MariaDB Connector/C (common on Debian and Ubuntu) has no separate CA-only mode: `VERIFY_CA` also checks the host name and fails through the HA address. Build it against the MySQL or Percona Server client library. `MySQLdb.get_client_info()` shows which library is in use.

> [!NOTE]
> **Other ways to connect**
>
> Connecting to one node address works and is supported, with `ssl_verify_identity=True` (PyMySQL) or `ssl_mode="VERIFY_IDENTITY"` (mysqlclient), but neither driver moves to another node by itself. It is not the default in this guide; consider it only when the cluster has no HA endpoint, and then let the application pick a node that accepts writes.

---

[All languages for Percona XtraDB Cluster and MariaDB Galera](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
