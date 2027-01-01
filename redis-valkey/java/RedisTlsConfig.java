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
