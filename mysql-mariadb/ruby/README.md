# Percona XtraDB Cluster and MariaDB Galera: Ruby mysql2, Trilogy and Rails

From the [Stratum CC Developer Guide: Percona XtraDB Cluster and MariaDB Galera](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


mysql2 0.5 links the system client library. With MariaDB Connector/C 3.3 it supports `:verify_ca` but not `:verify_identity`. The mysql2 README now names these options `tls_mode` / `tls_ca`; the `ssl_mode` / `sslca` names stay as aliases. Trilogy (Rails 7.1 and later) has its own TLS code and supports `verify_ca`.

### 1. Core driver (mysql2 gem)

**`connect.rb`**

```ruby
require "mysql2"

DB_HOST = "192.0.2.50"
CA_FILE = "/etc/myapp/certs/orders-galera-ca.crt"

def connect
  Mysql2::Client.new(
    host: DB_HOST,
    port: 3306,
    database: "orders",
    username: "orders_app",
    password: ENV.fetch("DB_PASSWORD"),
    # The HA address is not in the node certificates: chain check only.
    ssl_mode: :verify_ca,
    sslca: CA_FILE,
    connect_timeout: 5,
    read_timeout: 30,
    write_timeout: 30
  )
end

begin
  client = connect
  node = client.query("SELECT @@hostname AS node").first["node"]
  puts "Connected to #{node}"
rescue Mysql2::Error => e
  warn "Database error #{e.error_number}: #{e.message}"
  exit 1
ensure
  client&.close
end
```

### 2. Framework: Rails (config/database.yml)

**`config/database.yml`**

```yaml
production:
  adapter: trilogy # or mysql2
  host: 192.0.2.50
  port: 3306
  database: orders
  username: orders_app
  password: <%= ENV["DB_PASSWORD"] %>
  ssl_mode: verify_ca
  ssl_ca: /etc/myapp/certs/orders-galera-ca.crt # mysql2 adapter: sslca
  connect_timeout: 5
  read_timeout: 30
  pool: 10
```

**`app/lib/with_retry.rb`**

```ruby
module WithRetry
  TRANSIENT = [
    ActiveRecord::Deadlocked, # 1213
    ActiveRecord::LockWaitTimeout, # 1205
    ActiveRecord::ConnectionFailed # 2006, 2013
  ].freeze
  MAX_ATTEMPTS = 5
  MAX_DELAY = 8.0

  # Runs the block in one transaction, again on a transient error.
  def self.with_retry(&block)
    delay = 0.5
    attempt = 1
    begin
      ActiveRecord::Base.transaction(&block)
    rescue *TRANSIENT
      raise if attempt >= MAX_ATTEMPTS

      sleep delay
      delay = [delay * 2, MAX_DELAY].min
      attempt += 1
      retry
    end
  end
end
```

Rails reconnects and retries idempotent reads after a lost connection on its own. Wrap writes in `WithRetry.with_retry { Order.create!(request_id:, item:) }`; with a unique index on `request_id`, a repeated commit raises `ActiveRecord::RecordNotUnique` (1062) instead of storing the order twice.

> [!NOTE]
> **Other ways to connect**
>
> Connecting to one node address works and is supported, with `ssl_mode: :verify_identity` (mysql2 built against the MySQL client library, or Trilogy). Neither adapter moves to another node by itself, so it is not the default in this guide; consider it only when the cluster has no HA endpoint.

---

[All languages for Percona XtraDB Cluster and MariaDB Galera](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
