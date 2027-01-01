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
