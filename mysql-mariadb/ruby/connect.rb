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
