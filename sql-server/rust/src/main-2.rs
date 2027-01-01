mod config;
mod db;

use axum::{extract::State, http::StatusCode, routing::post, Json, Router};
use serde::Deserialize;
use tiberius::{error::Error, ToSql};

use db::{with_retry, Pool};

const INSERT_ORDER: &str = "\
    IF NOT EXISTS (SELECT 1 FROM dbo.orders WHERE order_key = @P1) \
    INSERT INTO dbo.orders (order_key, total) VALUES (@P1, @P2)";

#[derive(Deserialize)]
struct NewOrder {
    key: String, // idempotency key sent by the client
    total: f64,
}

async fn insert_order(pool: &Pool, order: &NewOrder) -> Result<(), Error> {
    // A failed checkout counts as an I/O error, so the retry covers it too.
    let mut conn = pool
        .get()
        .await
        .map_err(|e| std::io::Error::other(e.to_string()))?;
    let params: [&dyn ToSql; 2] = [&order.key.as_str(), &order.total];
    conn.execute(INSERT_ORDER, &params).await?;
    Ok(())
}

async fn create_order(
    State(pool): State<Pool>,
    Json(order): Json<NewOrder>,
) -> StatusCode {
    match with_retry(|| insert_order(&pool, &order)).await {
        Ok(()) => StatusCode::CREATED,
        Err(err) => {
            eprintln!("insert failed: {err}");
            StatusCode::SERVICE_UNAVAILABLE
        }
    }
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let pool = db::create_pool().await?;
    let app = Router::new()
        .route("/orders", post(create_order))
        .with_state(pool);
    let listener = tokio::net::TcpListener::bind("0.0.0.0:3000").await?;
    axum::serve(listener, app).await?;
    Ok(())
}
