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
