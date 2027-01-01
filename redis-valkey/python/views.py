from django.core.cache import cache
from django.http import JsonResponse


def visits(request):
    cache.add("visits", 0, timeout=None)  # create the counter once
    return JsonResponse({"visits": cache.incr("visits")})
