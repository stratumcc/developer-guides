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
