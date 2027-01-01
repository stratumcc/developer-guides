# Microsoft SQL Server: Python pyodbc, SQLAlchemy and Django (mssql-django)

From the [Stratum CC Developer Guide: Microsoft SQL Server](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


pyodbc 5.x with ODBC Driver 18 for SQL Server, SQLAlchemy 2.x and mssql-django for Django 5.2 or later. Microsoft's newer `mssql-python` driver is generally available and accepts the same `Encrypt` and `TrustServerCertificate` keywords; the examples use pyodbc, which most frameworks expect today.

### 1. Core driver (pyodbc)

**`connect.py`**

```python
import os
import sys
from contextlib import closing

import pyodbc

SERVER = "tcp:192.0.2.50,1433"  # Stratum HA address
DATABASE = "erp"
DB_USER = "erp_app"


def connect() -> pyodbc.Connection:
    # Braces keep ; and = in the password literal; } is written twice.
    password = os.environ["DB_PASSWORD"].replace("}", "}}")
    conn_str = (
        "Driver={ODBC Driver 18 for SQL Server};"
        f"Server={SERVER};Database={DATABASE};UID={DB_USER};"
        "Encrypt=strict;TrustServerCertificate=no;"
        "PWD={" + password + "};"
    )
    return pyodbc.connect(conn_str, timeout=5)


def main() -> int:
    sql = "SELECT name FROM dbo.customers WHERE id = ?"
    try:
        with closing(connect()) as conn:
            row = conn.execute(sql, 42).fetchone()
    except pyodbc.Error as err:
        print(f"query failed: {err}", file=sys.stderr)
        return 1
    print(row.name if row else "not found")
    return 0


if __name__ == "__main__":
    sys.exit(main())
```

### 2. SQLAlchemy (mssql+pyodbc)

**`db.py`**

```python
import os
import re
import time

from sqlalchemy import URL, create_engine, text
from sqlalchemy.exc import DBAPIError

TRANSIENT_CODES = {233, 596, 976, 978, 983, 1205, 3906, 4060, 10053, 10054}
TRANSIENT_STATES = {"08S01", "08001", "HYT00", "40001"}
MAX_ATTEMPTS = 5

url = URL.create(
    "mssql+pyodbc",
    username="erp_app",
    password=os.environ["DB_PASSWORD"],
    host="192.0.2.50",
    port=1433,
    database="erp",
    query={
        "driver": "ODBC Driver 18 for SQL Server",
        "Encrypt": "strict",
        "TrustServerCertificate": "no",
    },
)
engine = create_engine(
    url, pool_pre_ping=True, pool_recycle=600, connect_args={"timeout": 5}
)


def is_transient(err: DBAPIError) -> bool:
    if err.connection_invalidated:
        return True
    state = err.orig.args[0] if err.orig.args else ""
    text = str(err.orig)
    # pyodbc puts the SQL Server error number in the text, e.g. "(1205)".
    numbers = {int(n) for n in re.findall(r"\((\d+)\)", text)}
    # ODBC reports a session ended by the server without its number.
    ended = "terminated by the server" in text
    return state in TRANSIENT_STATES or ended or bool(numbers & TRANSIENT_CODES)


def with_retry(work):
    delay = 0.5
    for attempt in range(1, MAX_ATTEMPTS + 1):
        try:
            with engine.begin() as conn:  # commit, or roll back on error
                return work(conn)
        except DBAPIError as err:
            if not is_transient(err) or attempt == MAX_ATTEMPTS:
                raise
            time.sleep(delay)
            delay = min(delay * 2, 8)


INSERT_ORDER = text(
    "IF NOT EXISTS (SELECT 1 FROM dbo.orders WHERE order_key = :key) "
    "INSERT INTO dbo.orders (order_key, total) VALUES (:key, :total)"
)


def add_order(order_key: str, total: str) -> None:
    with_retry(
        lambda conn: conn.execute(
            INSERT_ORDER, {"key": order_key, "total": total}
        )
    )
```

`pool_pre_ping` drops connections that died in a failover before the application gets them. SQLAlchemy builds the ODBC connection string from the URL and escapes the password itself.

### 3. Framework: Django (mssql-django)

**`settings.py`**

```python
import os

DATABASES = {
    "default": {
        "ENGINE": "mssql",
        "NAME": "erp",
        "USER": "erp_app",
        "PASSWORD": os.environ["DB_PASSWORD"],
        "HOST": "192.0.2.50",
        "PORT": "1433",
        "CONN_MAX_AGE": 300,
        "CONN_HEALTH_CHECKS": True,
        "OPTIONS": {
            "driver": "ODBC Driver 18 for SQL Server",
            "extra_params": "Encrypt=strict;TrustServerCertificate=no",
            "connection_timeout": 5,
            "connection_retries": 3,
            "connection_retry_backoff_time": 2,
        },
    }
}
```

`connection_retries` covers opening a connection only. A write inside `transaction.atomic()` that fails during a failover needs a retry around the whole block, with the same logic as `with_retry`.

> [!NOTE]
> **Other ways to connect**
>
> Connecting to a node directly is supported, but it is not the default in this guide. Consider it only when the cluster has no HA endpoint: connect to the current primary's own address (`Server=tcp:192.0.2.11,1433`) with the same settings, then change the address after every switchover or failover. Reports can read from a secondary's own address with `ApplicationIntent=ReadOnly`.

---

[All languages for Microsoft SQL Server](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
