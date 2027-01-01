import io.lettuce.core.ClientOptions;
import io.lettuce.core.RedisClient;
import io.lettuce.core.RedisCommandExecutionException;
import io.lettuce.core.RedisCommandTimeoutException;
import io.lettuce.core.RedisConnectionException;
import io.lettuce.core.RedisException;
import io.lettuce.core.RedisURI;
import io.lettuce.core.SetArgs;
import io.lettuce.core.SocketOptions;
import io.lettuce.core.SslOptions;
import io.lettuce.core.SslVerifyMode;
import io.lettuce.core.api.StatefulRedisConnection;
import io.lettuce.core.api.sync.RedisCommands;
import java.io.File;
import java.time.Duration;
import java.util.List;
import java.util.function.Supplier;

public class Store {
    static final String CA_FILE = "/etc/myapp/certs/session-cache-ca.crt";
    static final int MAX_ATTEMPTS = 5;
    static final List<String> TRANSIENT =
        List.of("READONLY", "LOADING", "MASTERDOWN");

    public static void main(String[] args) {
        RedisURI uri = RedisURI.Builder.redis("192.0.2.50", 6379) // HA
            .withPassword(System.getenv("REDIS_PASSWORD").toCharArray())
            .withSsl(true)
            .withVerifyPeer(SslVerifyMode.CA) // chain only, not the name
            .withTimeout(Duration.ofSeconds(3))
            .build();

        RedisClient client = RedisClient.create();
        client.setOptions(ClientOptions.builder()
            .sslOptions(SslOptions.builder()
                .trustManager(new File(CA_FILE))
                .build())
            .socketOptions(SocketOptions.builder()
                .connectTimeout(Duration.ofSeconds(3))
                .build())
            .build());

        // One thread-safe connection; Lettuce reconnects by itself.
        try (StatefulRedisConnection<String, String> conn =
                client.connect(uri)) {
            RedisCommands<String, String> redis = conn.sync();
            String requestId = "7f3c9a1e"; // made once per business action
            String reply = withRetry(() -> redis.set("req:" + requestId,
                "done", SetArgs.Builder.nx().ex(86400)));
            // Replication is asynchronous: wait up to 1 s for one replica.
            long replicas = redis.waitForReplication(1, 1000);
            System.out.println((reply != null ? "recorded" : "already done")
                + ", replicas: " + replicas);
        } finally {
            client.shutdown();
        }
    }

    static boolean isTransient(RedisException e) {
        if (e instanceof RedisConnectionException
                || e instanceof RedisCommandTimeoutException) {
            return true;
        }
        String message = String.valueOf(e.getMessage());
        return e instanceof RedisCommandExecutionException
            && TRANSIENT.stream().anyMatch(message::startsWith);
    }

    static <T> T withRetry(Supplier<T> command) {
        long delayMillis = 500;
        for (int attempt = 1; ; attempt++) {
            try {
                return command.get();
            } catch (RedisException e) {
                if (!isTransient(e) || attempt >= MAX_ATTEMPTS) {
                    throw e;
                }
            }
            try {
                Thread.sleep(delayMillis);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
                throw new IllegalStateException("retry interrupted", e);
            }
            delayMillis = Math.min(delayMillis * 2, 8000);
        }
    }
}
