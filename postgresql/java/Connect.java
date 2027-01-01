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
