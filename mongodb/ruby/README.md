# MongoDB and Percona Server for MongoDB: Ruby mongo gem and Rails with Mongoid

From the [Stratum CC Developer Guide: MongoDB and Percona Server for MongoDB](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use the `mongo` gem 2.x and, in Rails, Mongoid 9. The driver 2.x names its TLS options with the `ssl_` prefix; the URI forms are `tls=true` and `tlsCAFile`. The Ruby driver always checks the host name, so it reaches the HA address only when the node certificates also name that address, which Stratum CC does from version 1.9.234; the samples therefore keep the full check.

### 1. Core driver (mongo)

**`db.rb`**

```ruby
require 'mongo'

HOSTS = ['192.0.2.50:27017'].freeze # HA endpoint
CA_FILE = '/etc/myapp/certs/catalog-mongo-ca.crt'.freeze

def connect(**extra)
  Mongo::Client.new(
    HOSTS,
    database: 'catalog',
    direct_connection: true,
    user: 'catalog_app',
    password: ENV.fetch('DB_PASSWORD'),
    auth_source: 'admin',
    ssl: true,
    ssl_ca_cert: CA_FILE,
    write_concern: { w: :majority },
    retry_writes: true,
    connect_timeout: 5,
    server_selection_timeout: 15,
    **extra
  )
end

if $PROGRAM_NAME == __FILE__
  begin
    client = connect
    puts client[:products].find(sku: 'A-100').first.inspect
    client.close
  rescue Mongo::Error => e
    warn "MongoDB error: #{e.message}"
    exit 1
  end
end
```

### 2. Framework: Rails (Mongoid, config/mongoid.yml)

**`config/mongoid.yml`**

```yaml
production:
  clients:
    default:
      database: catalog
      hosts:
        - 192.0.2.50:27017
      options:
        user: catalog_app
        password: <%= ENV.fetch("DB_PASSWORD") %>
        auth_source: admin
        direct_connection: true
        ssl: true
        ssl_ca_cert: /etc/myapp/certs/catalog-mongo-ca.crt
        write:
          w: majority
        connect_timeout: 5
        server_selection_timeout: 15
        max_pool_size: 50
        min_pool_size: 5
```

**`app/lib/mongo_retry.rb`**

```ruby
module MongoRetry
  TRANSIENT_CODES = [10_107, 189, 11_602].freeze
  MAX_ATTEMPTS = 5

  module_function

  def transient?(error)
    case error
    when Mongo::Error::SocketError, Mongo::Error::SocketTimeoutError,
         Mongo::Error::ConnectionPerished
      true
    when Mongo::Error::OperationFailure
      TRANSIENT_CODES.include?(error.code)
    else
      false
    end
  end

  # The driver retries a write once; an election can last longer than that.
  def with_retry
    delay = 0.5
    attempt = 1
    begin
      yield
    rescue Mongo::Error => e
      raise if attempt >= MAX_ATTEMPTS || !transient?(e)

      sleep delay
      delay = [delay * 2, 8].min
      attempt += 1
      retry
    end
  end
end
```

**`app/models/order.rb`**

```ruby
class Order
  include Mongoid::Document

  field :sku, type: String
  field :qty, type: Integer

  # The caller makes order_key, so a repeat finds the existing order.
  def self.place(order_key, sku)
    MongoRetry.with_retry do
      collection.update_one(
        { _id: order_key },
        { '$setOnInsert' => { sku: sku, qty: 1 } },
        upsert: true
      )
    end
  end
end
```

Mongoid renders `mongoid.yml` through ERB first, so the password comes from the environment; if it can contain YAML special characters, quote the value. The Ruby driver runs no multi-document transactions over a direct connection: through the HA endpoint, `with_transaction` fails with `TransactionsNotSupported`. An application that needs transactions uses the replica set string below; there `session.with_transaction do ... end` retries by itself.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, with Stratum CC older than 1.9.234, or when the application needs multi-document transactions, list the three members with `replica_set: 'catalog-mongo'` in place of `direct_connection: true`: `%w[192.0.2.11:27017 192.0.2.12:27017 192.0.2.13:27017]`. The driver then finds the primary and follows elections itself. This works and Stratum's console names it a good choice for drivers that support it; this guide uses the HA endpoint as its one default.

---

[All languages for MongoDB and Percona Server for MongoDB](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
