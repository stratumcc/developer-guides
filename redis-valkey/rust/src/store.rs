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
