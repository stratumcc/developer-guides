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
