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
