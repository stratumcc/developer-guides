# Redis and Valkey: Java Jedis, Lettuce and Spring Boot

From the [Stratum CC Developer Guide: Redis and Valkey](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Jedis 7.2 or later provides `RedisClient` and `SslVerifyMode`. Lettuce 6.1 or later has `SslVerifyMode`. Spring Boot 3.1 or later reads SSL bundles.

### 1. Core driver (redis.clients:jedis)

Jedis reads a trust store; convert the CA file once:

**`make-truststore.sh`**

```bash
keytool -importcert -noprompt -alias session-cache-ca -storetype PKCS12 \
  -file /etc/myapp/certs/session-cache-ca.crt \
  -keystore /etc/myapp/certs/session-cache-ca.p12 \
  -storepass:env TRUSTSTORE_PASSWORD
```

**`Connect.java`**

```java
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
```

### 2. Client with retries (io.lettuce:lettuce-core)

**`Store.java`**

```java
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
```

While Lettuce reconnects, it queues commands, so a failover often shows up as a command timeout; the helper treats that as transient too.

### 3. Framework: Spring Boot (spring-boot-starter-data-redis (Lettuce))

**`application.yml`**

```yaml
spring:
  data:
    redis:
      host: 192.0.2.50 # HA endpoint
      port: 6379
      password: ${REDIS_PASSWORD}
      timeout: 3s
      connect-timeout: 3s
      ssl:
        enabled: true
        bundle: session-cache
  ssl:
    bundle:
      pem:
        session-cache:
          truststore:
            certificate: file:/etc/myapp/certs/session-cache-ca.crt
```

SSL bundles have no switch for the host name check, so one customizer sets the Lettuce mode `CA` (Spring Boot 4 package shown; in Spring Boot 3 the interface is in `org.springframework.boot.autoconfigure.data.redis`):

**`RedisTlsConfig.java`**

```java
import io.lettuce.core.SslVerifyMode;
import org.springframework.boot.data.redis.autoconfigure.*;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;

@Configuration
public class RedisTlsConfig {
    // Node certificates do not name the HA address: check the chain only.
    @Bean
    LettuceClientConfigurationBuilderCustomizer verifyChainOnly() {
        return builder -> builder.useSsl().verifyPeer(SslVerifyMode.CA);
    }
}
```

**`VisitController.java`**

```java
import org.springframework.data.redis.core.StringRedisTemplate;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.RestController;

@RestController
public class VisitController {
    private final StringRedisTemplate redis;

    public VisitController(StringRedisTemplate redis) {
        this.redis = redis;
    }

    @GetMapping("/visits")
    public Long visits() {
        return redis.opsForValue().increment("visits");
    }
}
```

Lettuce reconnects by itself, so `@Retryable` is not needed for a failover. Spring Session and `@Cacheable` use this connection.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, Jedis (`RedisSentinelClient`), Lettuce (`RedisURI.Builder.sentinel(...)`) and Spring Boot (`spring.data.redis.sentinel.master: stratum` with the three `nodes` on port 26379) ask the Sentinels for the master. Full host name checks work there, because each connection goes to a named node.

---

[All languages for Redis and Valkey](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
