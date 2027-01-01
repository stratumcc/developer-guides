use std::{env, error::Error, path::PathBuf, time::Duration};

use mongodb::{
    options::{ClientOptions, Credential, Tls, TlsOptions},
    Client,
};

// HA endpoint: the proxies route every connection to the primary.
const URI: &str =
    "mongodb://192.0.2.50:27017/?directConnection=true&w=majority";
const CA_FILE: &str = "/etc/myapp/certs/catalog-mongo-ca.crt";

pub async fn client_options() -> Result<ClientOptions, Box<dyn Error>> {
    let mut opts = ClientOptions::parse(URI).await?;
    opts.credential = Some(
        Credential::builder()
            .username("catalog_app".to_string())
            .password(env::var("DB_PASSWORD")?)
            .source("admin".to_string())
            .build(),
    );
    opts.tls = Some(Tls::Enabled(
        TlsOptions::builder()
            .ca_file_path(PathBuf::from(CA_FILE))
            // Node certificates do not name the HA address: chain only.
            .allow_invalid_hostnames(true)
            .build(),
    ));
    opts.connect_timeout = Some(Duration::from_secs(5));
    opts.server_selection_timeout = Some(Duration::from_secs(15));
    Ok(opts)
}

pub async fn connect() -> Result<Client, Box<dyn Error>> {
    Ok(Client::with_options(client_options().await?)?)
}
