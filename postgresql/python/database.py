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
