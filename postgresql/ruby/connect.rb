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
