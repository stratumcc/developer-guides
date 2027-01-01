mod db;

use mongodb::bson::{doc, Document};

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let client = db::connect().await?;
    let products = client
        .database("catalog")
        .collection::<Document>("products");
    let product = products.find_one(doc! { "sku": "A-100" }).await?;
    println!("{product:?}");
    Ok(())
}
