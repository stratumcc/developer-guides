import os
import sys

from pymongo import MongoClient
from pymongo.errors import PyMongoError

HOST = "192.0.2.50"  # HA endpoint: the proxies route to the primary
CA_FILE = "/etc/myapp/certs/catalog-mongo-ca.crt"


def connect(**extra):
    return MongoClient(
        HOST,
        27017,
        directConnection=True,
        username="catalog_app",
        password=os.environ["DB_PASSWORD"],
        authSource="admin",
        tls=True,
        tlsCAFile=CA_FILE,
        # Node certificates do not name the HA address: chain only.
        tlsAllowInvalidHostnames=True,
        w="majority",
        retryWrites=True,
        connectTimeoutMS=5000,
        serverSelectionTimeoutMS=15000,
        **extra,
    )


def main():
    try:
        with connect() as client:
            print(client.catalog.products.find_one({"sku": "A-100"}))
    except PyMongoError as err:
        sys.exit(f"MongoDB error: {err}")


if __name__ == "__main__":
    main()
