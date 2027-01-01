require "redis"

HOST = "192.0.2.50" # HA endpoint: always the current master
PORT = 6379
CA_FILE = "/etc/myapp/certs/session-cache-ca.crt"

def connect
  Redis.new(
    host: HOST,
    port: PORT,
    password: ENV.fetch("REDIS_PASSWORD"),
    ssl: true,
    # Node certificates do not name the HA address: the chain is
    # checked against the CA, the host name is not.
    ssl_params: { ca_file: CA_FILE, verify_hostname: false },
    connect_timeout: 3,
    timeout: 3
  )
end

if $PROGRAM_NAME == __FILE__
  begin
    redis = connect
    redis.set("greeting", "hello")
    puts redis.get("greeting")
  rescue Redis::BaseError => e
    warn "Redis error: #{e.message}"
    exit 1
  end
end
