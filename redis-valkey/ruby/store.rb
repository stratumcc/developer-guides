require_relative "connect"

MAX_ATTEMPTS = 5
TRANSIENT_CODES = %w[READONLY LOADING MASTERDOWN].freeze

def transient?(error)
  case error
  when Redis::BaseConnectionError then true # includes timeouts
  when Redis::CommandError then error.message.start_with?(*TRANSIENT_CODES)
  else false
  end
end

def with_retry
  delay = 0.5
  attempt = 1
  begin
    yield
  rescue Redis::BaseError => e
    raise if !transient?(e) || attempt >= MAX_ATTEMPTS

    sleep(delay)
    delay = [delay * 2, 8].min
    attempt += 1
    retry
  end
end

# True the first time a request ID is seen, false on a repeat.
def record_once(redis, request_id)
  key = "req:#{request_id}"
  first = with_retry { redis.set(key, "done", nx: true, ex: 86_400) }
  # Replication is asynchronous: wait up to 1 s for one replica.
  warn "#{key} is not on a replica yet" if redis.call("WAIT", 1, 1000) < 1
  first
end
