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
