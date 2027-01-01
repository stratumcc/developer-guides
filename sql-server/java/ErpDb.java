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
