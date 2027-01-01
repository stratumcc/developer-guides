# Microsoft SQL Server: Java mssql-jdbc, HikariCP and Spring Boot

From the [Stratum CC Developer Guide: Microsoft SQL Server](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Microsoft JDBC Driver for SQL Server (mssql-jdbc 12.x or later) with Java 11 or later. The driver reads the CA from a trust store file; `encrypt=strict` (mssql-jdbc 11.2 and later) always checks the certificate and the name.

### 1. Core driver (mssql-jdbc)

**`create the trust store once`**

```bash
keytool -importcert -noprompt -alias erp-sqlserver-ca \
    -file /etc/myapp/certs/erp-sqlserver-ca.crt \
    -keystore /etc/myapp/certs/erp-sqlserver-ca.p12 -storetype PKCS12 \
    -storepass "$TRUSTSTORE_PASSWORD"
```

**`ErpDb.java`**

```java
import java.sql.Connection;
import java.sql.DriverManager;
import java.sql.PreparedStatement;
import java.sql.ResultSet;
import java.sql.SQLException;
import java.util.Properties;

public final class ErpDb {
    static final String CA_FILE = "/etc/myapp/certs/erp-sqlserver-ca.p12";
    static final String DB_USER = "erp_app";
    static final String URL = "jdbc:sqlserver://192.0.2.50:1433" // HA address
            + ";databaseName=erp;encrypt=strict"
            + ";trustStore=" + CA_FILE + ";trustStoreType=PKCS12"
            + ";loginTimeout=5;applicationName=erp-api";

    static String env(String name) {
        String value = System.getenv(name);
        if (value == null) {
            throw new IllegalStateException(name + " is not set");
        }
        return value;
    }

    static Connection connect() throws SQLException {
        Properties props = new Properties();
        props.setProperty("user", DB_USER);
        props.setProperty("password", env("DB_PASSWORD"));
        props.setProperty("trustStorePassword", env("TRUSTSTORE_PASSWORD"));
        return DriverManager.getConnection(URL, props);
    }

    public static void main(String[] args) {
        String sql = "SELECT name FROM dbo.customers WHERE id = ?";
        try (Connection conn = connect();
                PreparedStatement st = conn.prepareStatement(sql)) {
            st.setInt(1, 42);
            try (ResultSet rs = st.executeQuery()) {
                System.out.println(rs.next() ? rs.getString(1) : "not found");
            }
        } catch (SQLException e) {
            System.err.println("query failed: " + e.getMessage());
            System.exit(1);
        }
    }
}
```

### 2. Connection pool (HikariCP)

**`Db.java`**

```java
import com.zaxxer.hikari.HikariConfig;
import com.zaxxer.hikari.HikariDataSource;
import java.math.BigDecimal;
import java.sql.Connection;
import java.sql.PreparedStatement;
import java.sql.SQLException;
import java.util.Set;
import javax.sql.DataSource;

public final class Db {
    private static final Set<Integer> TRANSIENT_CODES =
            Set.of(233, 596, 976, 978, 983, 1205, 3906, 4060, 10053, 10054);
    private static final int MAX_ATTEMPTS = 5;
    private static final String INSERT_ORDER =
            "IF NOT EXISTS (SELECT 1 FROM dbo.orders WHERE order_key = ?)"
            + " INSERT INTO dbo.orders (order_key, total) VALUES (?, ?)";

    @FunctionalInterface
    public interface SqlWork<T> {
        T run(Connection conn) throws SQLException;
    }

    public static HikariDataSource createPool() {
        HikariConfig cfg = new HikariConfig();
        cfg.setJdbcUrl(ErpDb.URL);
        cfg.setUsername(ErpDb.DB_USER);
        cfg.setPassword(ErpDb.env("DB_PASSWORD"));
        cfg.addDataSourceProperty(
                "trustStorePassword", ErpDb.env("TRUSTSTORE_PASSWORD"));
        cfg.setConnectionTimeout(5_000);
        cfg.setMaxLifetime(600_000);
        cfg.setMaximumPoolSize(20);
        return new HikariDataSource(cfg);
    }

    static boolean isTransient(SQLException e) {
        String state = e.getSQLState(); // class 08: the connection was lost
        return TRANSIENT_CODES.contains(e.getErrorCode())
                || (state != null && state.startsWith("08"));
    }

    public static <T> T withRetry(DataSource ds, SqlWork<T> work)
            throws SQLException, InterruptedException {
        long delayMs = 500;
        for (int attempt = 1; ; attempt++) {
            try (Connection conn = ds.getConnection()) {
                conn.setAutoCommit(false);
                T result = work.run(conn);
                conn.commit();
                return result;
            } catch (SQLException e) {
                if (!isTransient(e) || attempt >= MAX_ATTEMPTS) {
                    throw e;
                }
                Thread.sleep(delayMs);
                delayMs = Math.min(delayMs * 2, 8_000);
            }
        }
    }

    public static void addOrder(
            DataSource ds, String orderKey, BigDecimal total)
            throws SQLException, InterruptedException {
        withRetry(ds, conn -> {
            try (PreparedStatement st = conn.prepareStatement(INSERT_ORDER)) {
                st.setString(1, orderKey);
                st.setString(2, orderKey);
                st.setBigDecimal(3, total);
                return st.executeUpdate();
            }
        });
    }
}
```

Closing a connection with an open transaction rolls it back, so a failed attempt leaves nothing behind. HikariCP replaces connections that broke during the failover.

### 3. Framework: Spring Boot (application.yml)

**`application.yml`**

```yaml
spring:
  datasource:
    url: jdbc:sqlserver://192.0.2.50:1433;databaseName=erp
    username: erp_app
    password: ${DB_PASSWORD}
    hikari:
      connection-timeout: 5000
      max-lifetime: 600000
      maximum-pool-size: 20
      data-source-properties:
        encrypt: strict
        trustStore: /etc/myapp/certs/erp-sqlserver-ca.p12
        trustStoreType: PKCS12
        trustStorePassword: ${TRUSTSTORE_PASSWORD}
        loginTimeout: "5"
```

Run writes through a helper like `Db.withRetry` above (or a retry template) so a transaction cut by a failover runs again from the start.

> [!NOTE]
> **Other ways to connect**
>
> Connecting to a node directly is supported, but it is not the default in this guide. Consider it only when the cluster has no HA endpoint: connect to the current primary's own address (`jdbc:sqlserver://192.0.2.11:1433`) with the same settings, then change the address after every switchover or failover. Reports can read from a secondary's own address with `applicationIntent=ReadOnly`.

---

[All languages for Microsoft SQL Server](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
