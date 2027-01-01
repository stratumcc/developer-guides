# Microsoft SQL Server: Ruby tiny_tds and Rails (activerecord-sqlserver-adapter)

From the [Stratum CC Developer Guide: Microsoft SQL Server](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


tiny_tds uses FreeTDS (a current 1.x release, built with OpenSSL or GnuTLS), and TLS is set in `freetds.conf`, not in Ruby. With `ca file` set, FreeTDS checks the chain and the host name (`check certificate hostname` is on by default), also through the HA address.

### 1. Core driver (tiny_tds + freetds.conf)

**`/etc/freetds/freetds.conf`**

```ini
[erp-sqlserver]
    host = 192.0.2.50
    port = 1433
    tds version = 7.4
    encryption = require
    ca file = /etc/myapp/certs/erp-sqlserver-ca.crt
```

**`connect.rb`**

```ruby
require "tiny_tds"

DATASERVER = "erp-sqlserver" # entry in freetds.conf, which holds the TLS setup

client = nil
begin
  client = TinyTds::Client.new(
    dataserver: DATASERVER,
    database: "erp",
    username: "erp_app",
    password: ENV.fetch("DB_PASSWORD"),
    login_timeout: 5,
    timeout: 30,
    appname: "erp-worker"
  )
  row = client.execute("SELECT name FROM dbo.customers WHERE id = 42").first
  puts row ? row["name"] : "not found"
rescue TinyTds::Error => e
  warn "query failed: #{e.message}"
  exit 1
ensure
  client&.close
end
```

Point FreeTDS at another file with the `FREETDSCONF` environment variable.

### 2. Framework: Rails (config/database.yml, a retry helper)

**`config/database.yml`**

```yaml
production:
  adapter: sqlserver
  dataserver: erp-sqlserver # freetds.conf entry with encryption and ca file
  database: erp
  username: erp_app
  password: <%= ENV["DB_PASSWORD"] %>
  login_timeout: 5
  timeout: 30
  pool: 10
  appname: erp-rails
```

**`app/lib/db_retry.rb`**

```ruby
module DbRetry
  TRANSIENT_CODES = [
    233, 596, 976, 978, 983, 1205, 3906, 4060, 10053, 10054
  ].freeze
  MAX_ATTEMPTS = 5

  module_function

  def transient?(error)
    return true if error.is_a?(ActiveRecord::ConnectionNotEstablished)

    cause = error.cause
    cause.is_a?(TinyTds::Error) &&
      TRANSIENT_CODES.include?(cause.db_error_number)
  end

  def with_retry(&block)
    delay = 0.5
    attempt = 1
    begin
      ActiveRecord::Base.transaction(&block)
    rescue ActiveRecord::ActiveRecordError => e
      raise unless attempt < MAX_ATTEMPTS && transient?(e)

      sleep delay
      delay = [delay * 2, 8].min
      attempt += 1
      retry
    end
  end
end
```

**`app/controllers/orders_controller.rb`**

```ruby
class OrdersController < ApplicationController
  def create
    # order_key has a unique index: a repeated request inserts nothing.
    DbRetry.with_retry do
      Order.find_or_create_by!(order_key: params.require(:order_key)) do |o|
        o.total = params.require(:total)
      end
    end
    head :created
  end
end
```

Rails reconnects after a lost connection, but a transaction cut by a failover must run again as a whole, which is what `DbRetry.with_retry` does.

> [!NOTE]
> **Other ways to connect**
>
> Connecting to a node directly is supported, but it is not the default in this guide. Consider it only when the cluster has no HA endpoint: connect to the current primary's own address (`host = 192.0.2.11` in freetds.conf), then change the address after every switchover or failover. The full check works there too.

---

[All languages for Microsoft SQL Server](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
