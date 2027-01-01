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
