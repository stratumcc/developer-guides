class OrdersController < ApplicationController
  def create
    # order_key has a unique index: a repeated request inserts nothing.
    DbRetry.with_retry do
      Order.find_or_create_by!(order_key: params.require(:order_key)) do |o|
        o.total = params.require(:total)
      end
    end
    head :created
  end
end
