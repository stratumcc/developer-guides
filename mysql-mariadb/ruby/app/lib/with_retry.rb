module WithRetry
  TRANSIENT = [
    ActiveRecord::Deadlocked, # 1213
    ActiveRecord::LockWaitTimeout, # 1205
    ActiveRecord::ConnectionFailed # 2006, 2013
  ].freeze
  MAX_ATTEMPTS = 5
  MAX_DELAY = 8.0

  # Runs the block in one transaction, again on a transient error.
  def self.with_retry(&block)
    delay = 0.5
    attempt = 1
    begin
      ActiveRecord::Base.transaction(&block)
    rescue *TRANSIENT
      raise if attempt >= MAX_ATTEMPTS

      sleep delay
      delay = [delay * 2, MAX_DELAY].min
      attempt += 1
      retry
    end
  end
end
