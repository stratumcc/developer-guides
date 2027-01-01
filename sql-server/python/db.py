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
