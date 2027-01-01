import com.mongodb.ConnectionString;
import com.mongodb.MongoClientSettings;
import com.mongodb.MongoCredential;
import com.mongodb.MongoException;
import com.mongodb.client.MongoClient;
import com.mongodb.client.MongoClients;
import com.mongodb.client.model.Filters;
import java.io.InputStream;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.KeyStore;
import java.security.cert.CertificateFactory;
import java.util.concurrent.TimeUnit;
import javax.net.ssl.SSLContext;
import javax.net.ssl.TrustManagerFactory;
import org.bson.Document;

public final class Connect {
    // HA endpoint: the proxies route every connection to the primary.
    static final String URI = "mongodb://192.0.2.50:27017/"
        + "?directConnection=true&w=majority";
    static final String CA_FILE = "/etc/myapp/certs/catalog-mongo-ca.crt";

    // The driver ignores tlsCAFile, so the CA goes into an SSLContext.
    static SSLContext clusterCa() throws Exception {
        KeyStore trust = KeyStore.getInstance(KeyStore.getDefaultType());
        trust.load(null, null);
        try (InputStream in = Files.newInputStream(Path.of(CA_FILE))) {
            trust.setCertificateEntry("cluster-ca", CertificateFactory
                .getInstance("X.509").generateCertificate(in));
        }
        TrustManagerFactory tmf = TrustManagerFactory.getInstance(
            TrustManagerFactory.getDefaultAlgorithm());
        tmf.init(trust);
        SSLContext ctx = SSLContext.getInstance("TLS");
        ctx.init(null, tmf.getTrustManagers(), null);
        return ctx;
    }

    static MongoClientSettings settings() throws Exception {
        String password = System.getenv("DB_PASSWORD");
        if (password == null) {
            throw new IllegalStateException("DB_PASSWORD is not set");
        }
        SSLContext ctx = clusterCa();
        return MongoClientSettings.builder()
            .applyConnectionString(new ConnectionString(URI))
            .credential(MongoCredential.createCredential(
                "catalog_app", "admin", password.toCharArray()))
            // Node certificates do not name the HA address: chain only.
            .applyToSslSettings(b -> b
                .enabled(true)
                .context(ctx)
                .invalidHostNameAllowed(true))
            .applyToSocketSettings(b -> b.connectTimeout(5, TimeUnit.SECONDS))
            .applyToClusterSettings(
                b -> b.serverSelectionTimeout(15, TimeUnit.SECONDS))
            .retryWrites(true)
            .build();
    }

    static MongoClient connect() throws Exception {
        return MongoClients.create(settings());
    }

    public static void main(String[] args) throws Exception {
        try (MongoClient client = connect()) {
            Document product = client.getDatabase("catalog")
                .getCollection("products")
                .find(Filters.eq("sku", "A-100"))
                .first();
            System.out.println(
                product == null ? "not found" : product.toJson());
        } catch (MongoException e) {
            System.err.println("MongoDB error: " + e.getMessage());
            System.exit(1);
        }
    }
}
