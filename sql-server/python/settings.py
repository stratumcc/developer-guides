import os

DATABASES = {
    "default": {
        "ENGINE": "mssql",
        "NAME": "erp",
        "USER": "erp_app",
        "PASSWORD": os.environ["DB_PASSWORD"],
        "HOST": "192.0.2.50",
        "PORT": "1433",
        "CONN_MAX_AGE": 300,
        "CONN_HEALTH_CHECKS": True,
        "OPTIONS": {
            "driver": "ODBC Driver 18 for SQL Server",
            "extra_params": "Encrypt=strict;TrustServerCertificate=no",
            "connection_timeout": 5,
            "connection_retries": 3,
            "connection_retry_backoff_time": 2,
        },
    }
}
