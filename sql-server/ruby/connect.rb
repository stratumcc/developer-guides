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
