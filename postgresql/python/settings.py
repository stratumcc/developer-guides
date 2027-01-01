# Fragment: merge this into your own file.
import os

DATABASES = {
    "default": {
        "ENGINE": "django.db.backends.postgresql",
        "HOST": "192.0.2.50",
        "PORT": "5432",
        "NAME": "billing",
        "USER": "billing_app",
        "PASSWORD": os.environ["DB_PASSWORD"],
        "CONN_MAX_AGE": 300,  # reuse connections for up to five minutes
        "CONN_HEALTH_CHECKS": True,  # test a reused connection first
        "OPTIONS": {
            "sslmode": "verify-ca",
            "sslrootcert": "/etc/myapp/certs/billing-pg-ca.crt",
            "connect_timeout": 5,
        },
    }
}
