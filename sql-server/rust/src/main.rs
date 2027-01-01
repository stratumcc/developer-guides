mod config;

use std::time::Duration;

use tiberius::Client;
use tokio::net::TcpStream;
use tokio_util::compat::TokioAsyncWriteCompatExt;

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let config = config::config();
    let connect = TcpStream::connect(config.get_addr());
    let tcp = tokio::time::timeout(Duration::from_secs(5), connect).await??;
    tcp.set_nodelay(true)?;
    let mut client = Client::connect(config, tcp.compat_write()).await?;

    let row = client
        .query("SELECT name FROM dbo.customers WHERE id = @P1", &[&42i32])
        .await?
        .into_row()
        .await?;
    let name: Option<&str> = row.as_ref().and_then(|r| r.get(0));
    println!("{}", name.unwrap_or("not found"));

    client.close().await?;
    Ok(())
}
