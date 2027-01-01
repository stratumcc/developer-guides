from django.db import transaction
from django.http import HttpRequest, HttpResponse
from django.views.decorators.http import require_POST

from .models import Payment


@require_POST
def create_payment(request: HttpRequest) -> HttpResponse:
    with transaction.atomic():
        Payment.objects.get_or_create(
            idempotency_key=request.POST["key"],
            defaults={"amount": int(request.POST["amount"])},
        )
    return HttpResponse(status=201)
