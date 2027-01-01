use std::error::Error;
use std::time::Duration;

use openssl::ssl::{SslConnector, SslMethod};
use postgres_openssl::MakeTlsConnector;
use tokio_postgres::config::{Config, SslMode};

const CA_FILE: &str = "/etc/myapp/certs/billing-pg-ca.crt";

#[tokio::main]
async fn main() -> Result<(), Box<dyn Error>> {
    let mut builder = SslConnector::builder(SslMethod::tls())?;
    builder.set_ca_file(CA_FILE)?;
    let mut tls = MakeTlsConnector::new(builder.build());
    // The certificate names the node, not the HA address: check the chain.
    tls.set_callback(|connect, _domain| {
        connect.set_verify_hostname(false);
        Ok(())
    });

    let mut config = Config::new();
    config
        .host("192.0.2.50") // HA endpoint
        .port(5432)
        .dbname("billing")
        .user("billing_app")
        .password(std::env::var("DB_PASSWORD")?)
        .ssl_mode(SslMode::Require)
        .connect_timeout(Duration::from_secs(5));

    let (client, connection) = config.connect(tls).await?;
    // The connection object drives the socket: run it in its own task.
    tokio::spawn(async move {
        if let Err(e) = connection.await {
            eprintln!("connection error: {e}");
        }
    });

    let row = client
        .query_one("SELECT host(inet_server_addr()), pg_is_in_recovery()", &[])
        .await?;
    let node: String = row.get(0);
    let standby: bool = row.get(1);
    println!("Connected to {node} (standby: {standby})");
    Ok(())
}
