# PostgreSQL: Java pgjdbc, HikariCP and Spring Boot

From the [Stratum CC Developer Guide: PostgreSQL](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use the PostgreSQL JDBC driver 42.7 or later. With `sslmode=verify-ca` it checks the certificate chain against `sslrootcert` and skips the host name check.

### 1. Core driver (org.postgresql:postgresql)

**`Connect.java`**

```java
import java.sql.Connection;
import java.sql.DriverManager;
import java.sql.ResultSet;
import java.sql.SQLException;
import java.sql.Statement;
import java.util.Objects;
import java.util.Properties;

public final class Connect {
  static final String CA_FILE = "/etc/myapp/certs/billing-pg-ca.crt";
  // HA endpoint: the certificate names the node, so check the chain only.
  static final String URL = "jdbc:postgresql://192.0.2.50:5432/billing"
      + "?sslmode=verify-ca&sslrootcert=" + CA_FILE
      + "&connectTimeout=5";

  static Connection connect() throws SQLException {
    Properties props = new Properties();
    props.setProperty("user", "billing_app");
    props.setProperty("password", Objects.requireNonNull(
        System.getenv("DB_PASSWORD"), "DB_PASSWORD is not set"));
    return DriverManager.getConnection(URL, props);
  }

  public static void main(String[] args) {
    String sql = "SELECT inet_server_addr(), pg_is_in_recovery()";
    try (Connection conn = connect();
        Statement stmt = conn.createStatement();
        ResultSet rs = stmt.executeQuery(sql)) {
      rs.next();
      System.out.printf("Connected to %s (standby: %b)%n",
          rs.getString(1), rs.getBoolean(2));
    } catch (SQLException e) {
      System.err.println("Connection failed: " + e.getMessage());
      System.exit(1);
    }
  }
}
```

`connectTimeout` is in seconds.

### 2. Connection pool and retry helper (HikariCP)

**`Db.java`**

```java
import com.zaxxer.hikari.HikariConfig;
import com.zaxxer.hikari.HikariDataSource;
import java.sql.Connection;
import java.sql.SQLException;
import java.util.Set;

public final class Db {
  private static final Set<String> TRANSIENT =
      Set.of("57P01", "57P02", "57P03", "25006", "40001", "40P01");
  private static final int MAX_ATTEMPTS = 5;

  @FunctionalInterface
  public interface Work<T> {
    T run(Connection conn) throws SQLException;
  }

  public static HikariDataSource connect() {
    HikariConfig config = new HikariConfig();
    config.setJdbcUrl(Connect.URL);
    config.setUsername("billing_app");
    config.setPassword(System.getenv("DB_PASSWORD"));
    config.setMaximumPoolSize(20);
    config.setConnectionTimeout(5_000);
    config.setMaxLifetime(300_000); // replace connections every 5 minutes
    config.setKeepaliveTime(60_000);
    return new HikariDataSource(config);
  }

  static boolean isTransient(SQLException e) {
    String state = e.getSQLState();
    return state != null
        && (state.startsWith("08") || TRANSIENT.contains(state));
  }

  public static <T> T withRetry(HikariDataSource pool, Work<T> work)
      throws SQLException, InterruptedException {
    long delayMs = 500;
    for (int attempt = 1; ; attempt++) {
      // On an error, HikariCP rolls back the open transaction at close.
      try (Connection conn = pool.getConnection()) {
        conn.setAutoCommit(false);
        T result = work.run(conn);
        conn.commit();
        return result;
      } catch (SQLException e) {
        if (!isTransient(e) || attempt == MAX_ATTEMPTS) {
          throw e;
        }
        if ("25006".equals(e.getSQLState())) {
          // The node is now a replica: retire every pooled connection.
          pool.getHikariPoolMXBean().softEvictConnections();
        }
        Thread.sleep(delayMs);
        delayMs = Math.min(delayMs * 2, 8_000);
      }
    }
  }
}
```

**`Payments.java`**

```java
import com.zaxxer.hikari.HikariDataSource;
import java.sql.PreparedStatement;
import java.sql.SQLException;

public final class Payments {
  private static final String INSERT = "INSERT INTO payments"
      + " (idempotency_key, amount) VALUES (?, ?)"
      + " ON CONFLICT (idempotency_key) DO NOTHING";

  public static void record(HikariDataSource pool, String key, long amount)
      throws SQLException, InterruptedException {
    Db.withRetry(pool, conn -> {
      try (PreparedStatement stmt = conn.prepareStatement(INSERT)) {
        stmt.setString(1, key);
        stmt.setLong(2, amount);
        return stmt.executeUpdate();
      }
    });
  }
}
```

### 3. Framework: Spring Boot (application.yml)

**`src/main/resources/application.yml`**

```yaml
spring:
  datasource:
    url: jdbc:postgresql://192.0.2.50:5432/billing
    username: billing_app
    password: ${DB_PASSWORD}
    hikari:
      maximum-pool-size: 20
      connection-timeout: 5000
      max-lifetime: 300000
      keepalive-time: 60000
      data-source-properties:
        sslmode: verify-ca
        sslrootcert: /etc/myapp/certs/billing-pg-ca.crt
        connectTimeout: 5
```

Hikari passes `data-source-properties` to the driver, which keeps the URL short. Put any retry (Spring Retry, or `@Retryable` in Spring Framework 7) outside the `@Transactional` method, so each attempt is a new transaction.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, pgjdbc takes several hosts in one URL and picks the primary: `jdbc:postgresql://192.0.2.11:5432,192.0.2.12:5432,192.0.2.13:5432/billing?targetServerType=primary&sslmode=verify-full`. Full host name verification works there, because each connection goes to a named node.

---

[All languages for PostgreSQL](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
