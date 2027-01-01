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
