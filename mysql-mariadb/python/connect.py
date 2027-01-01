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
