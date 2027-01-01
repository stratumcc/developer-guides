config.cache_store = :redis_cache_store, {
  url: "rediss://192.0.2.50:6379/1", # HA endpoint, TLS
  password: ENV.fetch("REDIS_PASSWORD"),
  ssl_params: {
    ca_file: "/etc/myapp/certs/session-cache-ca.crt",
    verify_hostname: false # the chain is still checked
  },
  connect_timeout: 3,
  read_timeout: 1,
  write_timeout: 1,
  reconnect_attempts: 1,
  namespace: "myapp-cache"
}
