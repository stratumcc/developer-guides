# Percona XtraDB Cluster and MariaDB Galera: Java Connector/J, MariaDB Connector/J, HikariCP and Spring Boot

From the [Stratum CC Developer Guide: Percona XtraDB Cluster and MariaDB Galera](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


MySQL Connector/J 8.0.13 or later (the examples use 26.10) for Percona XtraDB Cluster, MariaDB Connector/J 3.x or 4.x for MariaDB Galera. Both work with either server. MySQL Connector/J reads the CA from a JKS or PKCS12 trust store, made once with `keytool`; MariaDB Connector/J reads the PEM file directly.

### 1. Core driver (com.mysql:mysql-connector-j)

**`make-truststore.sh`**

```bash
keytool -importcert -noprompt -alias orders-galera-ca -storetype PKCS12 \
  -file /etc/myapp/certs/orders-galera-ca.crt \
  -keystore /etc/myapp/certs/orders-galera-ca.p12 \
  -storepass "$TRUSTSTORE_PASSWORD"
```

**`Connect.java`**

```java
import java.sql.Connection;
import java.sql.DriverManager;
import java.sql.ResultSet;
import java.sql.SQLException;
import java.sql.Statement;
import java.util.Properties;

public final class Connect {
    private static final String URL = "jdbc:mysql://192.0.2.50:3306/orders";
    private static final String DB_USER = "orders_app";
    private static final String TRUST_STORE =
            "file:/etc/myapp/certs/orders-galera-ca.p12";

    static Connection connect() throws SQLException {
        Properties props = new Properties();
        props.setProperty("user", DB_USER);
        props.setProperty("password", env("DB_PASSWORD"));
        // The HA address is not in the node certificates: chain check only.
        props.setProperty("sslMode", "VERIFY_CA");
        props.setProperty("trustCertificateKeyStoreUrl", TRUST_STORE);
        props.setProperty("trustCertificateKeyStoreType", "PKCS12");
        props.setProperty("trustCertificateKeyStorePassword",
                env("TRUSTSTORE_PASSWORD"));
        props.setProperty("connectTimeout", "5000"); // ms
        props.setProperty("socketTimeout", "30000"); // ms
        return DriverManager.getConnection(URL, props);
    }

    private static String env(String name) {
        String value = System.getenv(name);
        if (value == null) {
            throw new IllegalStateException(name + " is not set");
        }
        return value;
    }

    public static void main(String[] args) {
        try (Connection conn = connect();
                Statement stmt = conn.createStatement();
                ResultSet rs = stmt.executeQuery("SELECT @@hostname")) {
            rs.next();
            System.out.println("Connected to " + rs.getString(1));
        } catch (SQLException e) {
            System.err.println("Database error " + e.getErrorCode()
                    + ": " + e.getMessage());
            System.exit(1);
        }
    }
}
```

**`MariaDB Connector/J URL`**

```ini
jdbc:mariadb://192.0.2.50:3306/orders?sslMode=verify-ca
  &serverSslCert=/etc/myapp/certs/orders-galera-ca.crt&connectTimeout=5000
```

The MariaDB URL is one line in practice.

### 2. Connection pool and retry (com.zaxxer:HikariCP)

**`Db.java`**

```java
import com.zaxxer.hikari.HikariConfig;
import com.zaxxer.hikari.HikariDataSource;
import java.sql.Connection;
import java.sql.SQLException;
import java.util.Set;

public final class Db {
    private static final Set<Integer> TRANSIENT =
            Set.of(1213, 1205, 1047, 1290, 2006, 2013);
    private static final int MAX_ATTEMPTS = 5;
    private static final long MAX_DELAY_MS = 8_000;

    @FunctionalInterface
    public interface Work<T> {
        T run(Connection conn) throws SQLException;
    }

    private final HikariDataSource pool;

    public Db() {
        HikariConfig cfg = new HikariConfig();
        cfg.setJdbcUrl("jdbc:mysql://192.0.2.50:3306/orders");
        cfg.setUsername("orders_app");
        cfg.setPassword(System.getenv("DB_PASSWORD"));
        cfg.addDataSourceProperty("sslMode", "VERIFY_CA");
        cfg.addDataSourceProperty("trustCertificateKeyStoreUrl",
                "file:/etc/myapp/certs/orders-galera-ca.p12");
        cfg.addDataSourceProperty("trustCertificateKeyStoreType", "PKCS12");
        cfg.addDataSourceProperty("trustCertificateKeyStorePassword",
                System.getenv("TRUSTSTORE_PASSWORD"));
        cfg.setMaximumPoolSize(20);
        cfg.setConnectionTimeout(5_000);
        cfg.setMaxLifetime(600_000); // renew connections after a failover
        pool = new HikariDataSource(cfg);
    }

    static boolean isTransient(SQLException e) {
        String state = e.getSQLState();
        return TRANSIENT.contains(e.getErrorCode())
                || (state != null && state.startsWith("08")); // link lost
    }

    /** Runs work in one transaction, again on a transient error. */
    public <T> T withRetry(Work<T> work)
            throws SQLException, InterruptedException {
        long delay = 500;
        for (int attempt = 1; ; attempt++) {
            // HikariCP rolls back an open transaction when conn closes.
            try (Connection conn = pool.getConnection()) {
                conn.setAutoCommit(false);
                T result = work.run(conn);
                conn.commit();
                return result;
            } catch (SQLException e) {
                if (attempt >= MAX_ATTEMPTS || !isTransient(e)) {
                    throw e;
                }
                Thread.sleep(delay);
                delay = Math.min(delay * 2, MAX_DELAY_MS);
            }
        }
    }
}
```

### 3. Framework: Spring Boot (application.yml)

**`application.yml`**

```yaml
spring:
  datasource:
    url: jdbc:mysql://192.0.2.50:3306/orders
    username: orders_app
    password: ${DB_PASSWORD}
    hikari:
      connection-timeout: 5000
      max-lifetime: 600000
      maximum-pool-size: 20
      data-source-properties:
        sslMode: VERIFY_CA
        trustCertificateKeyStoreUrl: file:/etc/myapp/certs/orders-galera-ca.p12
        trustCertificateKeyStoreType: PKCS12
        trustCertificateKeyStorePassword: ${TRUSTSTORE_PASSWORD}
        connectTimeout: 5000
        socketTimeout: 30000
```

**`OrderService.java`**

```java
import org.springframework.dao.RecoverableDataAccessException;
import org.springframework.dao.TransientDataAccessException;
import org.springframework.orm.jpa.JpaSystemException;
import org.springframework.resilience.annotation.Retryable;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

@Service
public class OrderService {
    private final OrderRepository orders;

    public OrderService(OrderRepository orders) {
        this.orders = orders;
    }

    // request_id is unique: a repeated commit fails with 1062, no copy.
    @Retryable(
            includes = {TransientDataAccessException.class,
                RecoverableDataAccessException.class,
                JpaSystemException.class}, // rollback on a lost link
            maxRetries = 4, // 5 attempts in all
            delay = 500,
            multiplier = 2,
            maxDelay = 8000)
    @Transactional
    public void placeOrder(OrderRequest request) {
        orders.save(Order.from(request));
    }
}
```

Spring Framework 7 (Spring Boot 4) has `@Retryable` built in: put `@EnableResilientMethods` on a configuration class. The retry sits outside the transaction, so each attempt runs a fresh transaction. Spring maps 1213 and 1205 to `CannotAcquireLockException`, a `TransientDataAccessException`, and a lost connection to `RecoverableDataAccessException`; when the link breaks inside a JPA transaction, the failed rollback arrives as `JpaSystemException`, so it is retried too. The unique `request_id` keeps that safe.

> [!NOTE]
> **Other ways to connect**
>
> Both drivers also take a list of node addresses and pick a working node themselves (`jdbc:mysql://192.0.2.11,192.0.2.12,192.0.2.13/orders` with `failOverReadOnly=false`, or `jdbc:mariadb:sequential://...`). This works and is supported, with `VERIFY_IDENTITY` / `verify-full`, but it is not the default in this guide. Consider it only when the cluster has no HA endpoint.

---

[All languages for Percona XtraDB Cluster and MariaDB Galera](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
