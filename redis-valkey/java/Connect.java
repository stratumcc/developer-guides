import java.io.File;
import redis.clients.jedis.DefaultJedisClientConfig;
import redis.clients.jedis.JedisClientConfig;
import redis.clients.jedis.RedisClient;
import redis.clients.jedis.SslOptions;
import redis.clients.jedis.SslVerifyMode;
import redis.clients.jedis.exceptions.JedisException;

public class Connect {
    static final String HOST = "192.0.2.50"; // HA endpoint
    static final int PORT = 6379;
    static final File TRUSTSTORE =
        new File("/etc/myapp/certs/session-cache-ca.p12");

    public static void main(String[] args) {
        // Node certificates do not name the HA address: mode CA checks
        // the chain against the cluster CA, not the host name.
        SslOptions ssl = SslOptions.builder()
            .truststore(TRUSTSTORE,
                System.getenv("TRUSTSTORE_PASSWORD").toCharArray())
            .trustStoreType("PKCS12")
            .sslVerifyMode(SslVerifyMode.CA)
            .build();
        JedisClientConfig config = DefaultJedisClientConfig.builder()
            .password(System.getenv("REDIS_PASSWORD"))
            .sslOptions(ssl)
            .connectionTimeoutMillis(3000)
            .socketTimeoutMillis(3000)
            .build();

        try (RedisClient redis = RedisClient.builder()
                .hostAndPort(HOST, PORT)
                .clientConfig(config)
                .build()) {
            redis.set("greeting", "hello");
            System.out.println(redis.get("greeting"));
        } catch (JedisException e) {
            System.err.println("Redis error: " + e.getMessage());
            System.exit(1);
        }
    }
}
