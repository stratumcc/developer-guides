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
