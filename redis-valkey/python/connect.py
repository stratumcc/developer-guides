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
