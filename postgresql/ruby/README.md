# PostgreSQL: Ruby pg gem and Rails

From the [Stratum CC Developer Guide: PostgreSQL](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


The `pg` gem (1.5 or later) uses libpq, and Rails passes every libpq keyword in `database.yml` through to it.

### 1. Core driver (pg)

**`connect.rb`**

```ruby
require "pg"

CA_FILE = "/etc/myapp/certs/billing-pg-ca.crt"

PARAMS = {
  host: "192.0.2.50", # HA endpoint
  port: 5432,
  dbname: "billing",
  user: "billing_app",
  password: ENV.fetch("DB_PASSWORD"),
  sslmode: "verify-ca",
  sslrootcert: CA_FILE,
  connect_timeout: 5
}.freeze

def connect
  PG.connect(**PARAMS)
end

if $PROGRAM_NAME == __FILE__
  begin
    conn = connect
    row = conn.exec(
      "SELECT inet_server_addr() AS node, pg_is_in_recovery() AS standby"
    ).first
    puts "Connected to #{row["node"]} (standby: #{row["standby"]})"
  rescue PG::Error => e
    warn "Connection failed: #{e.message}"
    exit 1
  ensure
    conn&.close
  end
end
```

The retry helper opens a new connection for each attempt, which the endpoint sends to the current primary:

**`db.rb`**

```ruby
require_relative "connect"

TRANSIENT_ERRORS = [
  PG::ConnectionBad, PG::UnableToSend,
  PG::AdminShutdown, PG::CrashShutdown, PG::CannotConnectNow,
  PG::ReadOnlySqlTransaction,
  PG::TRSerializationFailure, PG::TRDeadlockDetected
].freeze
MAX_ATTEMPTS = 5

def with_retry
  delay = 0.5
  (1..MAX_ATTEMPTS).each do |attempt|
    conn = connect
    return conn.transaction { |c| yield c }
  rescue *TRANSIENT_ERRORS
    raise if attempt == MAX_ATTEMPTS

    sleep delay
    delay = [delay * 2, 8].min
  ensure
    conn&.close
  end
end

if $PROGRAM_NAME == __FILE__
  with_retry do |conn|
    conn.exec_params(
      "INSERT INTO payments (idempotency_key, amount) VALUES ($1, $2) " \
      "ON CONFLICT (idempotency_key) DO NOTHING",
      ["ord-1001", 2500]
    )
  end
end
```

### 2. Framework: Rails (config/database.yml)

**`config/database.yml`**

```yaml
production:
  adapter: postgresql
  host: 192.0.2.50
  port: 5432
  database: billing
  username: billing_app
  password: <%= ENV["DB_PASSWORD"] %>
  sslmode: verify-ca
  sslrootcert: /etc/myapp/certs/billing-pg-ca.crt
  connect_timeout: 5
  pool: 10
  idle_timeout: 300
  connection_retries: 3
```

**`app/controllers/payments_controller.rb`**

```ruby
class PaymentsController < ApplicationController
  def create
    # The unique index on idempotency_key makes a repeated request safe.
    Payment.create_or_find_by!(idempotency_key: params.require(:key)) do |p|
      p.amount = params.require(:amount)
    end
    head :created
  end
end
```

Rails reconnects and retries only safe, idempotent queries on its own (`connection_retries`, Rails 7.1 or later). Wrap business transactions in a retry that rescues `ActiveRecord::ConnectionFailed`, `ActiveRecord::SerializationFailure` and `ActiveRecord::Deadlocked`.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, the pg gem and Rails take the libpq node list: `host: 192.0.2.11,192.0.2.12,192.0.2.13` with `target_session_attrs: read-write` and `sslmode: verify-full`.

---

[All languages for PostgreSQL](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
