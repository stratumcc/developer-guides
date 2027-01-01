mod db;

use axum::{extract::State, http::StatusCode, routing::post, Json, Router};
use serde::Deserialize;
use sqlx::PgPool;

const INSERT_PAYMENT: &str = "INSERT INTO payments (idempotency_key, amount) \
    VALUES ($1, $2) ON CONFLICT (idempotency_key) DO NOTHING";

#[derive(Deserialize)]
struct NewPayment {
    key: String, // idempotency key from the caller
    amount: i64,
}

async fn create_payment(
    State(pool): State<PgPool>,
    Json(payment): Json<NewPayment>,
) -> StatusCode {
    let result = db::with_retry(|| {
        sqlx::query(INSERT_PAYMENT)
            .bind(&payment.key)
            .bind(payment.amount)
            .execute(&pool)
    })
    .await;
    match result {
        Ok(_) => StatusCode::CREATED,
        Err(e) => {
            eprintln!("payment insert failed: {e}");
            StatusCode::SERVICE_UNAVAILABLE
        }
    }
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error + Send + Sync>> {
    let pool = db::connect().await?;
    let app = Router::new()
        .route("/payments", post(create_payment))
        .with_state(pool);
    let listener = tokio::net::TcpListener::bind("0.0.0.0:8080").await?;
    axum::serve(listener, app).await?;
    Ok(())
}
