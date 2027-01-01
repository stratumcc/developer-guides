import org.springframework.dao.RecoverableDataAccessException;
import org.springframework.dao.TransientDataAccessException;
import org.springframework.orm.jpa.JpaSystemException;
import org.springframework.resilience.annotation.Retryable;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

@Service
public class OrderService {
    private final OrderRepository orders;

    public OrderService(OrderRepository orders) {
        this.orders = orders;
    }

    // request_id is unique: a repeated commit fails with 1062, no copy.
    @Retryable(
            includes = {TransientDataAccessException.class,
                RecoverableDataAccessException.class,
                JpaSystemException.class}, // rollback on a lost link
            maxRetries = 4, // 5 attempts in all
            delay = 500,
            multiplier = 2,
            maxDelay = 8000)
    @Transactional
    public void placeOrder(OrderRequest request) {
        orders.save(Order.from(request));
    }
}
