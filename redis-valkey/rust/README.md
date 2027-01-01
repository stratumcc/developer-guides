# Redis and Valkey: Rust redis-rs and Axum

From the [Stratum CC Developer Guide: Redis and Valkey](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use the redis crate 1.x with the features `tokio-rustls-comp`, `tls-rustls-insecure` and `connection-manager`, and the rustls crate 0.23, whose crypto provider the application installs once. The second feature adds `set_danger_accept_invalid_hostnames`, which skips only the host name check: the chain is still checked against the cluster CA.

### 1. Core driver (redis (redis-rs))

**`Cargo.toml`**

```toml
[dependencies]
redis = { version = "1", features = [
    "tokio-rustls-comp",
    "tls-rustls-insecure",
    "connection-manager",
] }
rustls = "0.23"
tokio = { version = "1", features = ["full"] }
axum = "0.8"
```

**`src/redis_conn.rs`**

```rust
use redis::{
    Client, ConnectionAddr, ConnectionInfo, IntoConnectionInfo,
    RedisConnectionInfo, RedisResult, TlsCertificates,
};

const HOST: &str = "192.0.2.50"; // HA endpoint: always the current master
const PORT: u16 = 6379;
const CA_FILE: &str = "/etc/myapp/certs/session-cache-ca.crt";

/// A client for the HA endpoint: TLS with the cluster CA, password.
pub fn connect() -> RedisResult<Client> {
    // redis-rs leaves the rustls crypto provider to the application.
    // Err only means that a provider is already installed.
    let _ = rustls::crypto::aws_lc_rs::default_provider().install_default();
    let password = std::env::var("REDIS_PASSWORD")
        .expect("REDIS_PASSWORD must be set");
    let addr = ConnectionAddr::TcpTls {
        host: HOST.to_string(),
        port: PORT,
        insecure: false,
        tls_params: None,
    };
    let info = addr.into_connection_info()?.set_redis_settings(
        RedisConnectionInfo::default().set_password(password),
    );
    let certs = TlsCertificates {
        client_tls: None,
        root_cert: Some(std::fs::read(CA_FILE)?),
    };
    let client = Client::build_with_tls(info, certs)?;

    // Node certificates do not name the HA address: keep the chain
    // check (root_cert above) and skip only the host name check.
    let info: ConnectionInfo = client.get_connection_info().clone();
    let mut addr = info.addr().clone();
    addr.set_danger_accept_invalid_hostnames(true);
    Client::open(info.set_addr(addr))
}
```

**`src/main.rs`**

```rust
mod redis_conn;

use std::time::Duration;

use redis::{AsyncCommands, AsyncConnectionConfig};

#[tokio::main]
async fn main() -> redis::RedisResult<()> {
    let client = redis_conn::connect()?;
    let config = AsyncConnectionConfig::new()
        .set_connection_timeout(Some(Duration::from_secs(3)))
        .set_response_timeout(Some(Duration::from_secs(3)));
    let mut conn = client
        .get_multiplexed_async_connection_with_config(&config)
        .await?;
    conn.set::<_, _, ()>("greeting", "hello").await?;
    let greeting: String = conn.get("greeting").await?;
    println!("{greeting}");
    Ok(())
}
```

An error returned from `main` is printed and the program exits with a non-zero code.

### 2. Shared connection with retries (redis::aio::ConnectionManager)

A `ConnectionManager` is cheap to clone, safe to share between tasks and opens a new connection after a connection error, so it replaces a pool.

**`src/store.rs`**

```rust
use std::time::Duration;

use redis::aio::{ConnectionManager, ConnectionManagerConfig};
use redis::{Client, Cmd, FromRedisValue, RedisError, RedisResult};

const MAX_ATTEMPTS: u32 = 5;
const TRANSIENT_CODES: [&str; 3] = ["READONLY", "LOADING", "MASTERDOWN"];

fn is_transient(err: &RedisError) -> bool {
    err.is_io_error()
        || err.is_timeout()
        || err.is_connection_dropped()
        || err.code().is_some_and(|code| TRANSIENT_CODES.contains(&code))
}

pub async fn manager(client: Client) -> RedisResult<ConnectionManager> {
    let config = ConnectionManagerConfig::new()
        .set_connection_timeout(Some(Duration::from_secs(3)))
        .set_response_timeout(Some(Duration::from_secs(3)));
    ConnectionManager::new_with_config(client, config).await
}

pub async fn with_retry<T: FromRedisValue>(
    conn: &ConnectionManager,
    cmd: &Cmd,
) -> RedisResult<T> {
    let mut delay = Duration::from_millis(500);
    let mut attempt = 1;
    loop {
        match cmd.query_async(&mut conn.clone()).await {
            Err(err) if is_transient(&err) && attempt < MAX_ATTEMPTS => {
                tokio::time::sleep(delay).await;
                delay = (delay * 2).min(Duration::from_secs(8));
                attempt += 1;
            }
            result => return result,
        }
    }
}

/// True the first time a request ID is seen, false on a repeat.
pub async fn record_once(
    conn: &ConnectionManager,
    request_id: &str,
) -> RedisResult<bool> {
    let mut set = redis::cmd("SET");
    set.arg(format!("req:{request_id}"))
        .arg("done")
        .arg("NX")
        .arg("EX")
        .arg(86_400);
    let reply: Option<String> = with_retry(conn, &set).await?;
    // Replication is asynchronous: wait up to 1 s for one replica.
    let replicas: i64 = redis::cmd("WAIT")
        .arg(1)
        .arg(1000)
        .query_async(&mut conn.clone())
        .await?;
    if replicas < 1 {
        eprintln!("req:{request_id} is not on a replica yet");
    }
    Ok(reply.is_some())
}
```

### 3. Framework: Axum (shared state)

The web service's `src/main.rs` replaces the one of tier 1.

**`src/main.rs`**

```rust
mod redis_conn;
mod store;

use axum::{extract::State, http::StatusCode, routing::get, Router};
use redis::aio::ConnectionManager;

async fn visits(
    State(conn): State<ConnectionManager>,
) -> Result<String, StatusCode> {
    let mut incr = redis::cmd("INCR");
    incr.arg("visits");
    match store::with_retry::<i64>(&conn, &incr).await {
        Ok(visits) => Ok(visits.to_string()),
        Err(err) => {
            eprintln!("incr visits: {err}");
            Err(StatusCode::SERVICE_UNAVAILABLE)
        }
    }
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let conn = store::manager(redis_conn::connect()?).await?;
    let app = Router::new().route("/visits", get(visits)).with_state(conn);
    let listener = tokio::net::TcpListener::bind("0.0.0.0:8080").await?;
    axum::serve(listener, app).await?;
    Ok(())
}
```

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, the `sentinel` feature adds `SentinelClientBuilder`, which asks the three Sentinels (port 26379) for the master, with its own TLS settings, certificates and passwords for the Sentinels and the data nodes.

---

[All languages for Redis and Valkey](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
