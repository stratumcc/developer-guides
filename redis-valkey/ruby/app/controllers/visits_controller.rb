class VisitsController < ApplicationController
  def show
    render json: { visits: Rails.cache.increment("visits") }
  end
end
