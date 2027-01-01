use sqlx::mysql::{MySqlConnectOptions, MySqlSslMode};
use sqlx::{Connection, MySqlConnection};

const DB_HOST: &str = "192.0.2.50";
const DB_NAME: &str = "orders";
const DB_USER: &str = "orders_app";
const CA_FILE: &str = "/etc/myapp/certs/orders-galera-ca.crt";

async fn connect() -> Result<MySqlConnection, Box<dyn std::error::Error>> {
    let password = std::env::var("DB_PASSWORD")
        .map_err(|_| "DB_PASSWORD is not set")?;
    let options = MySqlConnectOptions::new()
        .host(DB_HOST)
        .port(3306)
        .database(DB_NAME)
        .username(DB_USER)
        .password(&password)
        // The HA address is not in the node certificates: chain check only.
        .ssl_mode(MySqlSslMode::VerifyCa)
        .ssl_ca(CA_FILE);
    Ok(MySqlConnection::connect_with(&options).await?)
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let mut conn = connect().await?;
    let node: String = sqlx::query_scalar("SELECT @@hostname")
        .fetch_one(&mut conn)
        .await?;
    println!("Connected to {node}");
    conn.close().await?;
    Ok(())
}
