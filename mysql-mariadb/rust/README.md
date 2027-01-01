# Percona XtraDB Cluster and MariaDB Galera: Rust sqlx and Axum

From the [Stratum CC Developer Guide: Percona XtraDB Cluster and MariaDB Galera](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


sqlx 0.8 with the `mysql`, `runtime-tokio` and `tls-native-tls` features, plus tokio. With native TLS, `MySqlSslMode::VerifyCa` checks the chain without the host name. Avoid `tls-rustls` through the HA address: with current rustls releases sqlx still checks the IP address in `VerifyCa` mode, and the connection fails.

### 1. Core driver (sqlx (MySqlConnection))

**`src/main.rs`**

```rust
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
```

An error returned from `main` is printed and the program exits with a non-zero code.

### 2. Pool and retry (sqlx::MySqlPool)

**`src/db.rs`**

```rust
use std::future::Future;
use std::time::Duration;

use sqlx::mysql::{
    MySqlConnectOptions, MySqlDatabaseError, MySqlPool, MySqlPoolOptions,
    MySqlSslMode,
};

const CA_FILE: &str = "/etc/myapp/certs/orders-galera-ca.crt";
const TRANSIENT: [u16; 4] = [1213, 1205, 1047, 1290];
const MAX_ATTEMPTS: u32 = 5;
const MAX_DELAY: Duration = Duration::from_secs(8);

pub async fn connect() -> Result<MySqlPool, sqlx::Error> {
    let password = std::env::var("DB_PASSWORD").map_err(|_| {
        sqlx::Error::Configuration("DB_PASSWORD is not set".into())
    })?;
    let options = MySqlConnectOptions::new()
        .host("192.0.2.50")
        .port(3306)
        .database("orders")
        .username("orders_app")
        .password(&password)
        .ssl_mode(MySqlSslMode::VerifyCa)
        .ssl_ca(CA_FILE);
    MySqlPoolOptions::new()
        .max_connections(20)
        .acquire_timeout(Duration::from_secs(5))
        .max_lifetime(Duration::from_secs(600))
        .test_before_acquire(true)
        .connect_with(options)
        .await
}

pub fn is_transient(err: &sqlx::Error) -> bool {
    match err {
        // Lost connections (2006, 2013) arrive as I/O errors.
        sqlx::Error::Io(_) | sqlx::Error::PoolTimedOut => true,
        sqlx::Error::Database(db) => db
            .try_downcast_ref::<MySqlDatabaseError>()
            .is_some_and(|e| TRANSIENT.contains(&e.number())),
        _ => false,
    }
}

/// Runs `op` again on a transient error, with exponential backoff.
pub async fn with_retry<T, F, Fut>(mut op: F) -> Result<T, sqlx::Error>
where
    F: FnMut() -> Fut,
    Fut: Future<Output = Result<T, sqlx::Error>>,
{
    let mut delay = Duration::from_millis(500);
    let mut attempt = 1;
    loop {
        match op().await {
            Err(err) if attempt < MAX_ATTEMPTS && is_transient(&err) => {
                tokio::time::sleep(delay).await;
                delay = (delay * 2).min(MAX_DELAY);
                attempt += 1;
            }
            result => return result,
        }
    }
}

/// request_id is unique: a repeated commit fails with 1062, not a copy.
pub async fn place_order(
    pool: &MySqlPool,
    request_id: &str,
    item: &str,
) -> Result<(), sqlx::Error> {
    with_retry(|| async {
        // Dropping an uncommitted transaction rolls it back.
        let mut tx = pool.begin().await?;
        sqlx::query("INSERT INTO orders (request_id, item) VALUES (?, ?)")
            .bind(request_id)
            .bind(item)
            .execute(&mut *tx)
            .await?;
        tx.commit().await
    })
    .await
}
```

### 3. Framework: Axum (axum 0.8 state)

**`src/main.rs`**

```rust
use axum::extract::{Path, State};
use axum::http::StatusCode;
use axum::routing::get;
use axum::Router;
use sqlx::MySqlPool;

mod db;

async fn order_item(
    State(pool): State<MySqlPool>,
    Path(id): Path<u64>,
) -> Result<String, StatusCode> {
    sqlx::query_scalar::<_, String>("SELECT item FROM orders WHERE id = ?")
        .bind(id)
        .fetch_optional(&pool)
        .await
        .map_err(|err| {
            eprintln!("database error: {err}");
            StatusCode::INTERNAL_SERVER_ERROR
        })?
        .ok_or(StatusCode::NOT_FOUND)
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let pool = db::connect().await?;
    let app = Router::new()
        .route("/orders/{id}", get(order_item))
        .with_state(pool);
    let listener = tokio::net::TcpListener::bind("0.0.0.0:8080").await?;
    axum::serve(listener, app).await?;
    Ok(())
}
```

> [!NOTE]
> **Other ways to connect**
>
> Connecting to one node address works and is supported, with `MySqlSslMode::VerifyIdentity` for full verification. sqlx does not move to another node by itself, so it is not the default in this guide; consider it only when the cluster has no HA endpoint.

---

[All languages for Percona XtraDB Cluster and MariaDB Galera](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
