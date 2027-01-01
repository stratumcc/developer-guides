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
