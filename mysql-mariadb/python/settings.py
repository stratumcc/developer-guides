import os

DATABASES = {
    "default": {
        "ENGINE": "django.db.backends.mysql",  # uses mysqlclient
        "HOST": "192.0.2.50",
        "PORT": "3306",
        "NAME": "orders",
        "USER": "orders_app",
        "PASSWORD": os.environ["DB_PASSWORD"],
        "CONN_MAX_AGE": 60,
        "CONN_HEALTH_CHECKS": True,
        "OPTIONS": {
            "ssl_mode": "VERIFY_CA",
            "ssl": {"ca": "/etc/myapp/certs/orders-galera-ca.crt"},
            "connect_timeout": 5,
            "charset": "utf8mb4",
        },
    }
}
