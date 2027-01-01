class PaymentsController < ApplicationController
  def create
    # The unique index on idempotency_key makes a repeated request safe.
    Payment.create_or_find_by!(idempotency_key: params.require(:key)) do |p|
      p.amount = params.require(:amount)
    end
    head :created
  end
end
