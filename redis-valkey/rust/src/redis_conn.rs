use redis::{
    Client, ConnectionAddr, ConnectionInfo, IntoConnectionInfo,
    RedisConnectionInfo, RedisResult, TlsCertificates,
};

const HOST: &str = "192.0.2.50"; // HA endpoint: always the current master
const PORT: u16 = 6379;
const CA_FILE: &str = "/etc/myapp/certs/session-cache-ca.crt";

/// A client for the HA endpoint: TLS with the cluster CA, password.
pub fn connect() -> RedisResult<Client> {
    // redis-rs leaves the rustls crypto provider to the application.
    // Err only means that a provider is already installed.
    let _ = rustls::crypto::aws_lc_rs::default_provider().install_default();
    let password = std::env::var("REDIS_PASSWORD")
        .expect("REDIS_PASSWORD must be set");
    let addr = ConnectionAddr::TcpTls {
        host: HOST.to_string(),
        port: PORT,
        insecure: false,
        tls_params: None,
    };
    let info = addr.into_connection_info()?.set_redis_settings(
        RedisConnectionInfo::default().set_password(password),
    );
    let certs = TlsCertificates {
        client_tls: None,
        root_cert: Some(std::fs::read(CA_FILE)?),
    };
    let client = Client::build_with_tls(info, certs)?;

    // Node certificates do not name the HA address: keep the chain
    // check (root_cert above) and skip only the host name check.
    let info: ConnectionInfo = client.get_connection_info().clone();
    let mut addr = info.addr().clone();
    addr.set_danger_accept_invalid_hostnames(true);
    Client::open(info.set_addr(addr))
}
