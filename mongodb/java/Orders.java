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
