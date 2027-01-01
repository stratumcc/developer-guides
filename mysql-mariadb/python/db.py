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
