import os

CACHES = {
    "default": {
        "BACKEND": "django.core.cache.backends.redis.RedisCache",
        "LOCATION": "rediss://192.0.2.50:6379/0",  # HA endpoint, TLS
        "OPTIONS": {
            "password": os.environ["REDIS_PASSWORD"],
            "ssl_ca_certs": "/etc/myapp/certs/session-cache-ca.crt",
            "ssl_check_hostname": False,  # the chain is still checked
            "socket_connect_timeout": 3,
            "socket_timeout": 3,
        },
    }
}
SESSION_ENGINE = "django.contrib.sessions.backends.cache"
