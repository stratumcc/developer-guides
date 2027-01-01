# MongoDB and Percona Server for MongoDB: Java MongoDB Java sync driver and Spring Boot

From the [Stratum CC Developer Guide: MongoDB and Percona Server for MongoDB](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use `org.mongodb:mongodb-driver-sync` 5.x. The Java driver does not read `tlsCAFile`: it trusts the JVM trust store, so give it the cluster CA through an `SSLContext` (shown here) or a trust store created with `keytool -importcert`.

### 1. Core driver (mongodb-driver-sync)

**`Connect.java`**

```java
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
```

### 2. Connection pool and retry helper (the driver's own pool)

HikariCP is for JDBC and does not apply. `MongoClient` holds its own pool: create one per application, from the settings of tier 1, and share it.

**`Orders.java`**

```java
import com.mongodb.MongoClientSettings;
import com.mongodb.MongoException;
import com.mongodb.MongoSecurityException;
import com.mongodb.MongoSocketException;
import com.mongodb.client.MongoClient;
import com.mongodb.client.MongoClients;
import com.mongodb.client.MongoCollection;
import com.mongodb.client.model.Filters;
import com.mongodb.client.model.UpdateOptions;
import com.mongodb.client.model.Updates;
import java.util.Set;
import java.util.concurrent.TimeUnit;
import java.util.function.Supplier;
import org.bson.Document;

public final class Orders {
    private static final Set<Integer> TRANSIENT_CODES =
        Set.of(10107, 189, 11602);
    private static final int MAX_ATTEMPTS = 5;

    static MongoClient pooledClient() throws Exception {
        MongoClientSettings settings = MongoClientSettings
            .builder(Connect.settings())
            .applyToConnectionPoolSettings(b -> b
                .maxSize(50)
                .minSize(5)
                .maxConnectionIdleTime(10, TimeUnit.MINUTES))
            .build();
        return MongoClients.create(settings);
    }

    static boolean isTransient(MongoException e) {
        // A connection lost during the login arrives as a security error.
        Throwable cause = e instanceof MongoSecurityException
            ? e.getCause() : e;
        return cause instanceof MongoSocketException
            || TRANSIENT_CODES.contains(e.getCode());
    }

    // The driver retries a write once; an election can last longer than that.
    static <T> T withRetry(Supplier<T> op) throws InterruptedException {
        long delayMs = 500;
        for (int attempt = 1; ; attempt++) {
            try {
                return op.get();
            } catch (MongoException e) {
                if (attempt >= MAX_ATTEMPTS || !isTransient(e)) {
                    throw e;
                }
                Thread.sleep(delayMs);
                delayMs = Math.min(delayMs * 2, 8_000);
            }
        }
    }

    // The caller makes orderKey, so a repeat finds the existing order.
    static void placeOrder(MongoCollection<Document> orders, String orderKey,
            String sku) throws InterruptedException {
        withRetry(() -> orders.updateOne(
            Filters.eq("_id", orderKey),
            Updates.combine(
                Updates.setOnInsert("sku", sku),
                Updates.setOnInsert("qty", 1)),
            new UpdateOptions().upsert(true)));
    }
}
```

For a multi-document change use `ClientSession.withTransaction(...)`, which retries on `TransientTransactionError` and `UnknownTransactionCommitResult` by itself.

### 3. Framework: Spring Boot (spring-boot-starter-data-mongodb with an SSL bundle)

**`application.yml`**

```yaml
spring:
  mongodb:
    host: 192.0.2.50
    port: 27017
    database: catalog
    username: catalog_app
    password: ${DB_PASSWORD}
    authentication-database: admin
    ssl:
      enabled: true
      bundle: catalog-mongo
  ssl:
    bundle:
      pem:
        catalog-mongo:
          truststore:
            certificate: file:/etc/myapp/certs/catalog-mongo-ca.crt
```

**`MongoTuning.java`**

```java
import com.mongodb.WriteConcern;
import com.mongodb.connection.ClusterConnectionMode;
import java.util.concurrent.TimeUnit;
import org.springframework.boot.mongodb.autoconfigure
    .MongoClientSettingsBuilderCustomizer;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;

@Configuration
class MongoTuning {
    @Bean
    MongoClientSettingsBuilderCustomizer haEndpoint() {
        return b -> b
            .writeConcern(WriteConcern.MAJORITY)
            .retryWrites(true)
            // Node certificates do not name the HA address: chain only.
            .applyToSslSettings(s -> s.invalidHostNameAllowed(true))
            .applyToSocketSettings(s -> s.connectTimeout(5, TimeUnit.SECONDS))
            .applyToClusterSettings(c -> c
                .mode(ClusterConnectionMode.SINGLE)
                .serverSelectionTimeout(15, TimeUnit.SECONDS));
    }
}
```

This is Spring Boot 4. On Spring Boot 3.x the same keys sit under `spring.data.mongodb` and the customizer is `org.springframework.boot.autoconfigure.mongo.MongoClientSettingsBuilderCustomizer`. Separate properties avoid URL-encoding the password in `uri`. The customizer import is split over two lines only to fit the page. `ClusterConnectionMode.SINGLE` is the Java form of `directConnection=true`.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, the driver finds the primary itself from the member list: `mongodb://192.0.2.11:27017,192.0.2.12:27017,192.0.2.13:27017/?replicaSet=catalog-mongo`, with the host name check left on (in Spring Boot: `additional-hosts` and `replica-set-name`). This works and Stratum's console names it a good choice for drivers that support it; this guide uses the HA endpoint as its one default.

---

[All languages for MongoDB and Percona Server for MongoDB](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
