use axum::extract::{Path, State};
use axum::http::StatusCode;
use axum::routing::get;
use axum::Router;
use sqlx::MySqlPool;

mod db;

async fn order_item(
    State(pool): State<MySqlPool>,
    Path(id): Path<u64>,
) -> Result<String, StatusCode> {
    sqlx::query_scalar::<_, String>("SELECT item FROM orders WHERE id = ?")
        .bind(id)
        .fetch_optional(&pool)
        .await
        .map_err(|err| {
            eprintln!("database error: {err}");
            StatusCode::INTERNAL_SERVER_ERROR
        })?
        .ok_or(StatusCode::NOT_FOUND)
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let pool = db::connect().await?;
    let app = Router::new()
        .route("/orders/{id}", get(order_item))
        .with_state(pool);
    let listener = tokio::net::TcpListener::bind("0.0.0.0:8080").await?;
    axum::serve(listener, app).await?;
    Ok(())
}
