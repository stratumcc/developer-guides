module DbRetry
  TRANSIENT_CODES = [
    233, 596, 976, 978, 983, 1205, 3906, 4060, 10053, 10054
  ].freeze
  MAX_ATTEMPTS = 5

  module_function

  def transient?(error)
    return true if error.is_a?(ActiveRecord::ConnectionNotEstablished)

    cause = error.cause
    cause.is_a?(TinyTds::Error) &&
      TRANSIENT_CODES.include?(cause.db_error_number)
  end

  def with_retry(&block)
    delay = 0.5
    attempt = 1
    begin
      ActiveRecord::Base.transaction(&block)
    rescue ActiveRecord::ActiveRecordError => e
      raise unless attempt < MAX_ATTEMPTS && transient?(e)

      sleep delay
      delay = [delay * 2, 8].min
      attempt += 1
      retry
    end
  end
end
