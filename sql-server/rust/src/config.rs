use std::time::Duration;

use tiberius::{AuthMethod, Config, EncryptionLevel};

const HA_ADDRESS: &str = "192.0.2.50"; // Stratum HA address
const CA_FILE: &str = "/etc/myapp/certs/erp-sqlserver-ca.crt";

pub fn config() -> Config {
    let password =
        std::env::var("DB_PASSWORD").expect("DB_PASSWORD is not set");
    let mut config = Config::new();
    config.host(HA_ADDRESS);
    config.port(1433);
    config.database("erp");
    config.authentication(AuthMethod::sql_server("erp_app", password));
    config.encryption(EncryptionLevel::Required);
    config.trust_cert_ca(CA_FILE);
    config.handshake_timeout(Some(Duration::from_secs(5)));
    config
}
