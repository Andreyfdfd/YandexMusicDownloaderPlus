"""Audius read-only catalog search; only candidates marked downloadable are flagged."""
import json
import os
from urllib.parse import urlencode
from urllib.request import Request, urlopen
from urllib.error import HTTPError, URLError
from .models import Candidate

API = "https://api.audius.co/v1/tracks/search"


class ProviderError(RuntimeError):
    pass


def search(query, api_key=None, limit=20, timeout=20):
    api_key = api_key or os.environ.get("YMDPLUS_AUDIUS_API_KEY")
    params = {"query": query, "limit": max(1, min(int(limit), 50))}
    headers = {"User-Agent": "YandexMusicDownloaderPlus/0.4"}
    if api_key:
        headers["x-api-key"] = api_key
    request = Request(API + "?" + urlencode(params), headers=headers)
    try:
        with urlopen(request, timeout=timeout) as response:
            payload = json.loads(response.read().decode("utf-8"))
    except (HTTPError, URLError, TimeoutError, ValueError) as exc:
        raise ProviderError(f"Audius API request failed: {exc}") from exc
    if payload.get("status") not in (None, "success"):
        raise ProviderError("Audius returned an unsuccessful API status.")
    result = []
    for track in payload.get("data", []):
        downloadable = track.get("is_downloadable") is True or track.get("downloadable") is True
        permalink = track.get("permalink", "")
        result.append(Candidate(
            provider="Audius", provider_id=str(track.get("id", "")),
            title=track.get("title", ""), artists=(track.get("user") or {}).get("name", ""),
            duration_seconds=track.get("duration"), isrc=track.get("isrc", ""), url=permalink,
            download_url=(f"https://api.audius.co/v1/tracks/{track.get('id')}/download" if downloadable else ""),
            download_allowed=downloadable, artwork_url=(track.get("artwork") or {}).get("150x150", ""),
        ))
    return result
