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
