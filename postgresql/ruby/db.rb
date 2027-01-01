require_relative "connect"

TRANSIENT_ERRORS = [
  PG::ConnectionBad, PG::UnableToSend,
  PG::AdminShutdown, PG::CrashShutdown, PG::CannotConnectNow,
  PG::ReadOnlySqlTransaction,
  PG::TRSerializationFailure, PG::TRDeadlockDetected
].freeze
MAX_ATTEMPTS = 5

def with_retry
  delay = 0.5
  (1..MAX_ATTEMPTS).each do |attempt|
    conn = connect
    return conn.transaction { |c| yield c }
  rescue *TRANSIENT_ERRORS
    raise if attempt == MAX_ATTEMPTS

    sleep delay
    delay = [delay * 2, 8].min
  ensure
    conn&.close
  end
end

if $PROGRAM_NAME == __FILE__
  with_retry do |conn|
    conn.exec_params(
      "INSERT INTO payments (idempotency_key, amount) VALUES ($1, $2) " \
      "ON CONFLICT (idempotency_key) DO NOTHING",
      ["ord-1001", 2500]
    )
  end
end
