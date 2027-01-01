mod db;
mod orders;

use axum::{
    extract::{Path, State},
    http::StatusCode,
    routing::get,
    Json, Router,
};
use mongodb::{
    bson::{doc, Document},
    Client,
};

async fn product(
    State(client): State<Client>,
    Path(sku): Path<String>,
) -> Result<Json<Document>, StatusCode> {
    let products = client
        .database("catalog")
        .collection::<Document>("products");
    let found = products
        .find_one(doc! { "sku": sku })
        .await
        .map_err(|err| {
            eprintln!("find product: {err}");
            StatusCode::SERVICE_UNAVAILABLE
        })?;
    found.map(Json).ok_or(StatusCode::NOT_FOUND)
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let client = orders::pooled_client().await?;
    let app = Router::new()
        .route("/products/{sku}", get(product))
        .with_state(client);
    let listener = tokio::net::TcpListener::bind("0.0.0.0:3000").await?;
    axum::serve(listener, app).await?;
    Ok(())
}
