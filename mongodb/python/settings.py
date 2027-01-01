import os

DATABASES = {
    "default": {
        "ENGINE": "django_mongodb_backend",
        "HOST": "mongodb://192.0.2.50:27017/",
        "NAME": "catalog",
        "USER": "catalog_app",
        "PASSWORD": os.environ["DB_PASSWORD"],
        "OPTIONS": {
            "directConnection": True,
            "authSource": "admin",
            "tls": True,
            "tlsCAFile": "/etc/myapp/certs/catalog-mongo-ca.crt",
            "tlsAllowInvalidHostnames": True,
            "w": "majority",
            "retryWrites": True,
            "connectTimeoutMS": 5000,
            "serverSelectionTimeoutMS": 15000,
        },
    },
}
DEFAULT_AUTO_FIELD = "django_mongodb_backend.fields.ObjectIdAutoField"
