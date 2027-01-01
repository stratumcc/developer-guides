class Order
  include Mongoid::Document

  field :sku, type: String
  field :qty, type: Integer

  # The caller makes order_key, so a repeat finds the existing order.
  def self.place(order_key, sku)
    MongoRetry.with_retry do
      collection.update_one(
        { _id: order_key },
        { '$setOnInsert' => { sku: sku, qty: 1 } },
        upsert: true
      )
    end
  end
end
