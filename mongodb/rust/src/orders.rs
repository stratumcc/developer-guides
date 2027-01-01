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
