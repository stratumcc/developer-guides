# PostgreSQL: Rust tokio-postgres, sqlx and Axum

From the [Stratum CC Developer Guide: PostgreSQL](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


TLS for tokio-postgres comes from `postgres-openssl`, which checks the chain against the cluster CA; the example turns off only the host name check. sqlx (0.8 or later) does the same with `PgSslMode::VerifyCa`.

### 1. Core async driver (tokio-postgres + postgres-openssl)

**`src/bin/connect.rs`**

```rust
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
```

`SslMode::Require` forces TLS; the OpenSSL connector does the verification.

### 2. Pool and retry helper (sqlx PgPool)

**`src/db.rs`**

```rust
use std::error::Error;
use std::future::Future;
use std::time::Duration;

use sqlx::postgres::{PgConnectOptions, PgPoolOptions, PgSslMode};
use sqlx::PgPool;

const CA_FILE: &str = "/etc/myapp/certs/billing-pg-ca.crt";
const TRANSIENT: [&str; 6] =
    ["57P01", "57P02", "57P03", "25006", "40001", "40P01"];
const MAX_ATTEMPTS: u32 = 5;

pub async fn connect() -> Result<PgPool, Box<dyn Error + Send + Sync>> {
    let password = std::env::var("DB_PASSWORD")?;
    // HA endpoint: the certificate names the node, so check the chain.
    let options = PgConnectOptions::new()
        .host("192.0.2.50")
        .port(5432)
        .database("billing")
        .username("billing_app")
        .password(&password)
        .ssl_mode(PgSslMode::VerifyCa)
        .ssl_root_cert(CA_FILE);
    let pool = PgPoolOptions::new()
        .max_connections(20)
        .acquire_timeout(Duration::from_secs(5))
        .max_lifetime(Duration::from_secs(300))
        .test_before_acquire(true)
        .connect_with(options)
        .await?;
    Ok(pool)
}

pub fn is_transient(err: &sqlx::Error) -> bool {
    match err {
        sqlx::Error::Io(_) | sqlx::Error::PoolTimedOut => true,
        sqlx::Error::Database(db) => db.code().is_some_and(|code| {
            code.starts_with("08") || TRANSIENT.contains(&code.as_ref())
        }),
        _ => false,
    }
}

pub async fn with_retry<T, F, Fut>(mut work: F) -> Result<T, sqlx::Error>
where
    F: FnMut() -> Fut,
    Fut: Future<Output = Result<T, sqlx::Error>>,
{
    let mut delay = Duration::from_millis(500);
    let mut attempt = 1;
    loop {
        match work().await {
            Err(e) if attempt < MAX_ATTEMPTS && is_transient(&e) => {
                tokio::time::sleep(delay).await;
                delay = (delay * 2).min(Duration::from_secs(8));
                attempt += 1;
            }
            result => return result,
        }
    }
}
```

### 3. Framework: Axum (State with the pool)

**`src/main.rs`**

```rust
mod db;

use axum::{extract::State, http::StatusCode, routing::post, Json, Router};
use serde::Deserialize;
use sqlx::PgPool;

const INSERT_PAYMENT: &str = "INSERT INTO payments (idempotency_key, amount) \
    VALUES ($1, $2) ON CONFLICT (idempotency_key) DO NOTHING";

#[derive(Deserialize)]
struct NewPayment {
    key: String, // idempotency key from the caller
    amount: i64,
}

async fn create_payment(
    State(pool): State<PgPool>,
    Json(payment): Json<NewPayment>,
) -> StatusCode {
    let result = db::with_retry(|| {
        sqlx::query(INSERT_PAYMENT)
            .bind(&payment.key)
            .bind(payment.amount)
            .execute(&pool)
    })
    .await;
    match result {
        Ok(_) => StatusCode::CREATED,
        Err(e) => {
            eprintln!("payment insert failed: {e}");
            StatusCode::SERVICE_UNAVAILABLE
        }
    }
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error + Send + Sync>> {
    let pool = db::connect().await?;
    let app = Router::new()
        .route("/payments", post(create_payment))
        .with_state(pool);
    let listener = tokio::net::TcpListener::bind("0.0.0.0:8080").await?;
    axum::serve(listener, app).await?;
    Ok(())
}
```

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, tokio-postgres takes several `.host()` calls with `.target_session_attrs(TargetSessionAttrs::ReadWrite)` and keeps the primary; leave the host name check on there. sqlx takes one host only.

---

[All languages for PostgreSQL](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
