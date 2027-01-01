module MongoRetry
  TRANSIENT_CODES = [10_107, 189, 11_602].freeze
  MAX_ATTEMPTS = 5

  module_function

  def transient?(error)
    case error
    when Mongo::Error::SocketError, Mongo::Error::SocketTimeoutError,
         Mongo::Error::ConnectionPerished
      true
    when Mongo::Error::OperationFailure
      TRANSIENT_CODES.include?(error.code)
    else
      false
    end
  end

  # The driver retries a write once; an election can last longer than that.
  def with_retry
    delay = 0.5
    attempt = 1
    begin
      yield
    rescue Mongo::Error => e
      raise if attempt >= MAX_ATTEMPTS || !transient?(e)

      sleep delay
      delay = [delay * 2, 8].min
      attempt += 1
      retry
    end
  end
end
