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
