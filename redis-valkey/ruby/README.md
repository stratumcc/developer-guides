# Redis and Valkey: Ruby redis gem and Rails

From the [Stratum CC Developer Guide: Redis and Valkey](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


The redis gem 5 or later runs on redis-client, which passes `ssl_params` to Ruby's `OpenSSL::SSL::SSLContext`; `verify_hostname: false` turns off only the host name check.

### 1. Core driver (redis (redis-rb))

**`connect.rb`**

```ruby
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
```

**`store.rb`**

```ruby
require_relative "connect"

MAX_ATTEMPTS = 5
TRANSIENT_CODES = %w[READONLY LOADING MASTERDOWN].freeze

def transient?(error)
  case error
  when Redis::BaseConnectionError then true # includes timeouts
  when Redis::CommandError then error.message.start_with?(*TRANSIENT_CODES)
  else false
  end
end

def with_retry
  delay = 0.5
  attempt = 1
  begin
    yield
  rescue Redis::BaseError => e
    raise if !transient?(e) || attempt >= MAX_ATTEMPTS

    sleep(delay)
    delay = [delay * 2, 8].min
    attempt += 1
    retry
  end
end

# True the first time a request ID is seen, false on a repeat.
def record_once(redis, request_id)
  key = "req:#{request_id}"
  first = with_retry { redis.set(key, "done", nx: true, ex: 86_400) }
  # Replication is asynchronous: wait up to 1 s for one replica.
  warn "#{key} is not on a replica yet" if redis.call("WAIT", 1, 1000) < 1
  first
end
```

### 2. Framework: Rails (cache store (Rails 7.1 to 8.1))

**`config/environments/production.rb`**

```ruby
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
```

**`app/controllers/visits_controller.rb`**

```ruby
class VisitsController < ApplicationController
  def show
    render json: { visits: Rails.cache.increment("visits") }
  end
end
```

Rails hands these options to `Redis.new`.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, `Redis.new(name: "stratum", sentinels: [...], role: :master, sentinel_password: ...)` with the three Sentinels (port 26379), `ssl: true` and the CA file asks the Sentinels for the master, with the host name check on. Rails takes the same keys in `redis_cache_store`.

---

[All languages for Redis and Valkey](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
