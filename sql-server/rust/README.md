# Microsoft SQL Server: Rust tiberius, bb8-tiberius and Axum

From the [Stratum CC Developer Guide: Microsoft SQL Server](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


tiberius 0.13 (async, runtime independent) with the `rustls` feature, bb8 0.9 with bb8-tiberius 0.17, and Axum 0.8. `trust_cert_ca` adds the cluster CA to the operating system's roots rather than replacing them. sqlx has no SQL Server support in current releases.

### 1. Core driver (tiberius)

**`Cargo.toml`**

```toml
[dependencies]
axum = "0.8"
bb8 = "0.9"
bb8-tiberius = { version = "0.17", features = ["tls"] }
serde = { version = "1", features = ["derive"] }
tokio = { version = "1", features = ["full"] }
tokio-util = { version = "0.7", features = ["compat"] }

[dependencies.tiberius]
version = "0.13"
default-features = false
features = ["rustls", "tds73"]
```

**`src/config.rs`**

```rust
use std::time::Duration;

use tiberius::{AuthMethod, Config, EncryptionLevel};

const HA_ADDRESS: &str = "192.0.2.50"; // Stratum HA address
const CA_FILE: &str = "/etc/myapp/certs/erp-sqlserver-ca.crt";

pub fn config() -> Config {
    let password =
        std::env::var("DB_PASSWORD").expect("DB_PASSWORD is not set");
    let mut config = Config::new();
    config.host(HA_ADDRESS);
    config.port(1433);
    config.database("erp");
    config.authentication(AuthMethod::sql_server("erp_app", password));
    config.encryption(EncryptionLevel::Required);
    config.trust_cert_ca(CA_FILE);
    config.handshake_timeout(Some(Duration::from_secs(5)));
    config
}
```

**`src/main.rs`**

```rust
mod config;

use std::time::Duration;

use tiberius::Client;
use tokio::net::TcpStream;
use tokio_util::compat::TokioAsyncWriteCompatExt;

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let config = config::config();
    let connect = TcpStream::connect(config.get_addr());
    let tcp = tokio::time::timeout(Duration::from_secs(5), connect).await??;
    tcp.set_nodelay(true)?;
    let mut client = Client::connect(config, tcp.compat_write()).await?;

    let row = client
        .query("SELECT name FROM dbo.customers WHERE id = @P1", &[&42i32])
        .await?
        .into_row()
        .await?;
    let name: Option<&str> = row.as_ref().and_then(|r| r.get(0));
    println!("{}", name.unwrap_or("not found"));

    client.close().await?;
    Ok(())
}
```

An error returned from `main` is printed and the process exits with status 1.

### 2. Connection pool (bb8-tiberius)

**`src/db.rs`**

```rust
use std::future::Future;
use std::time::Duration;

use bb8_tiberius::ConnectionManager;
use tiberius::error::Error;

use crate::config::config;

pub type Pool = bb8::Pool<ConnectionManager>;

const TRANSIENT_CODES: &[u32] = &[
    233, 596, 976, 978, 983, 1205, 3906, 4060, 10053, 10054,
];
const MAX_ATTEMPTS: u32 = 5;

pub async fn create_pool() -> Result<Pool, bb8_tiberius::Error> {
    bb8::Pool::builder()
        .max_size(20)
        .connection_timeout(Duration::from_secs(5))
        .test_on_check_out(true)
        .build(ConnectionManager::new(config()))
        .await
}

pub fn is_transient(err: &Error) -> bool {
    match err {
        Error::Server(token) => TRANSIENT_CODES.contains(&token.code()),
        Error::Io { .. } => true,
        _ => false,
    }
}

pub async fn with_retry<T, F, Fut>(mut work: F) -> Result<T, Error>
where
    F: FnMut() -> Fut,
    Fut: Future<Output = Result<T, Error>>,
{
    let mut delay = Duration::from_millis(500);
    let mut attempt = 1;
    loop {
        match work().await {
            Err(err) if attempt < MAX_ATTEMPTS && is_transient(&err) => {
                tokio::time::sleep(delay).await;
                delay = (delay * 2).min(Duration::from_secs(8));
                attempt += 1;
            }
            result => return result,
        }
    }
}
```

### 3. Framework: Axum (pool in the router state)

**`src/main.rs`**

```rust
mod config;
mod db;

use axum::{extract::State, http::StatusCode, routing::post, Json, Router};
use serde::Deserialize;
use tiberius::{error::Error, ToSql};

use db::{with_retry, Pool};

const INSERT_ORDER: &str = "\
    IF NOT EXISTS (SELECT 1 FROM dbo.orders WHERE order_key = @P1) \
    INSERT INTO dbo.orders (order_key, total) VALUES (@P1, @P2)";

#[derive(Deserialize)]
struct NewOrder {
    key: String, // idempotency key sent by the client
    total: f64,
}

async fn insert_order(pool: &Pool, order: &NewOrder) -> Result<(), Error> {
    // A failed checkout counts as an I/O error, so the retry covers it too.
    let mut conn = pool
        .get()
        .await
        .map_err(|e| std::io::Error::other(e.to_string()))?;
    let params: [&dyn ToSql; 2] = [&order.key.as_str(), &order.total];
    conn.execute(INSERT_ORDER, &params).await?;
    Ok(())
}

async fn create_order(
    State(pool): State<Pool>,
    Json(order): Json<NewOrder>,
) -> StatusCode {
    match with_retry(|| insert_order(&pool, &order)).await {
        Ok(()) => StatusCode::CREATED,
        Err(err) => {
            eprintln!("insert failed: {err}");
            StatusCode::SERVICE_UNAVAILABLE
        }
    }
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let pool = db::create_pool().await?;
    let app = Router::new()
        .route("/orders", post(create_order))
        .with_state(pool);
    let listener = tokio::net::TcpListener::bind("0.0.0.0:3000").await?;
    axum::serve(listener, app).await?;
    Ok(())
}
```

This `src/main.rs` replaces the one from tier 1; `src/config.rs` and `src/db.rs` stay as shown.

> [!NOTE]
> **Other ways to connect**
>
> Connecting to a node directly is supported, but it is not the default in this guide. Consider it only when the cluster has no HA endpoint: connect to the current primary's own address (`config.host("192.0.2.11")`) with the same settings, then change the address after every switchover or failover. Reports can read from a secondary's own address with `config.readonly(true)`.

---

[All languages for Microsoft SQL Server](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
