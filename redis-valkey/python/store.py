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
