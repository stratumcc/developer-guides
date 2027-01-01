# MongoDB and Percona Server for MongoDB: Rust mongodb crate and Axum

From the [Stratum CC Developer Guide: MongoDB and Percona Server for MongoDB](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use the `mongodb` crate 3.x with Tokio. `allow_invalid_hostnames`, which the HA address needs, exists only with the `openssl-tls` feature (the default TLS backend is rustls), so turn that feature on.

### 1. Core driver (mongodb)

**`Cargo.toml`**

```toml
[dependencies]
mongodb = { version = "3", features = ["openssl-tls"] }
tokio = { version = "1", features = ["full"] }
```

**`src/db.rs`**

```rust
use std::{env, error::Error, path::PathBuf, time::Duration};

use mongodb::{
    options::{ClientOptions, Credential, Tls, TlsOptions},
    Client,
};

// HA endpoint: the proxies route every connection to the primary.
const URI: &str =
    "mongodb://192.0.2.50:27017/?directConnection=true&w=majority";
const CA_FILE: &str = "/etc/myapp/certs/catalog-mongo-ca.crt";

pub async fn client_options() -> Result<ClientOptions, Box<dyn Error>> {
    let mut opts = ClientOptions::parse(URI).await?;
    opts.credential = Some(
        Credential::builder()
            .username("catalog_app".to_string())
            .password(env::var("DB_PASSWORD")?)
            .source("admin".to_string())
            .build(),
    );
    opts.tls = Some(Tls::Enabled(
        TlsOptions::builder()
            .ca_file_path(PathBuf::from(CA_FILE))
            // Node certificates do not name the HA address: chain only.
            .allow_invalid_hostnames(true)
            .build(),
    ));
    opts.connect_timeout = Some(Duration::from_secs(5));
    opts.server_selection_timeout = Some(Duration::from_secs(15));
    Ok(opts)
}

pub async fn connect() -> Result<Client, Box<dyn Error>> {
    Ok(Client::with_options(client_options().await?)?)
}
```

**`src/main.rs`**

```rust
mod db;

use mongodb::bson::{doc, Document};

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let client = db::connect().await?;
    let products = client
        .database("catalog")
        .collection::<Document>("products");
    let product = products.find_one(doc! { "sku": "A-100" }).await?;
    println!("{product:?}");
    Ok(())
}
```

An error returned from `main` is printed and the program exits with a non-zero status.

### 2. Pool settings and retry helper (the Client is the pool)

sqlx and diesel do not support MongoDB. `Client` holds its own pool and is cheap to clone: create it once and share it.

**`src/orders.rs`**

```rust
use std::{error::Error, future::Future, time::Duration};

use mongodb::{
    bson::{doc, Document},
    error::ErrorKind,
    Client, Collection,
};

use crate::db;

const TRANSIENT_CODES: [i32; 3] = [10107, 189, 11602];
const MAX_ATTEMPTS: u32 = 5;

pub async fn pooled_client() -> Result<Client, Box<dyn Error>> {
    let mut opts = db::client_options().await?;
    opts.max_pool_size = Some(50);
    opts.min_pool_size = Some(5);
    opts.max_idle_time = Some(Duration::from_secs(600));
    Ok(Client::with_options(opts)?)
}

fn is_transient(err: &mongodb::error::Error) -> bool {
    match err.kind.as_ref() {
        ErrorKind::Io(_) => true,
        ErrorKind::Command(e) => TRANSIENT_CODES.contains(&e.code),
        _ => false,
    }
}

// The driver retries a write once; an election can last longer than that.
pub async fn with_retry<T, F, Fut>(mut op: F) -> mongodb::error::Result<T>
where
    F: FnMut() -> Fut,
    Fut: Future<Output = mongodb::error::Result<T>>,
{
    let mut delay = Duration::from_millis(500);
    let mut attempt = 1;
    loop {
        match op().await {
            Err(err) if attempt < MAX_ATTEMPTS && is_transient(&err) => {
                tokio::time::sleep(delay).await;
                delay = (delay * 2).min(Duration::from_secs(8));
                attempt += 1;
            }
            result => return result,
        }
    }
}

// The caller makes order_key, so a repeat finds the existing order.
pub async fn place_order(
    orders: &Collection<Document>,
    order_key: &str,
    sku: &str,
) -> mongodb::error::Result<()> {
    with_retry(|| async move {
        orders
            .update_one(
                doc! { "_id": order_key },
                doc! { "$setOnInsert": { "sku": sku, "qty": 1 } },
            )
            .upsert(true)
            .await
    })
    .await?;
    Ok(())
}
```

For a multi-document change use the session's `start_transaction().and_run(...)` helper, which retries on the transaction error labels by itself.

### 3. Framework: Axum (axum 0.8, shared Client in state)

**`src/main.rs`**

```rust
mod db;
mod orders;

use axum::{
    extract::{Path, State},
    http::StatusCode,
    routing::get,
    Json, Router,
};
use mongodb::{
    bson::{doc, Document},
    Client,
};

async fn product(
    State(client): State<Client>,
    Path(sku): Path<String>,
) -> Result<Json<Document>, StatusCode> {
    let products = client
        .database("catalog")
        .collection::<Document>("products");
    let found = products
        .find_one(doc! { "sku": sku })
        .await
        .map_err(|err| {
            eprintln!("find product: {err}");
            StatusCode::SERVICE_UNAVAILABLE
        })?;
    found.map(Json).ok_or(StatusCode::NOT_FOUND)
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let client = orders::pooled_client().await?;
    let app = Router::new()
        .route("/products/{sku}", get(product))
        .with_state(client);
    let listener = tokio::net::TcpListener::bind("0.0.0.0:3000").await?;
    axum::serve(listener, app).await?;
    Ok(())
}
```

In the web service this `main.rs` takes the place of the one in tier 1; add `axum = "0.8"` to `Cargo.toml`.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, parse the member list instead: `mongodb://192.0.2.11:27017,192.0.2.12:27017,192.0.2.13:27017/?replicaSet=catalog-mongo`, and drop `allow_invalid_hostnames` (the default rustls backend is then enough). The driver finds the primary and follows elections itself. This works and Stratum's console names it a good choice for drivers that support it; this guide uses the HA endpoint as its one default.

---

[All languages for MongoDB and Percona Server for MongoDB](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
