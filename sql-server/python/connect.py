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
