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
