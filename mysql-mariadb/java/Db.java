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
