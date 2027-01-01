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
