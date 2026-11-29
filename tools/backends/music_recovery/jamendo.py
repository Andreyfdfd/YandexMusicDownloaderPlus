"""Jamendo catalog search. Requires a developer client_id; download permission is API-declared."""
import json
import os
from urllib.parse import urlencode
from urllib.request import Request, urlopen
from urllib.error import HTTPError, URLError
from .models import Candidate


API = "https://api.jamendo.com/v3.0/tracks/"


class ProviderError(RuntimeError):
    pass


def search(query, client_id=None, limit=20, timeout=20):
    client_id = client_id or os.environ.get("YMDPLUS_JAMENDO_CLIENT_ID")
    if not client_id:
        raise ProviderError("Jamendo search requires YMDPLUS_JAMENDO_CLIENT_ID (register an API client ID).")
    params = {
        "client_id": client_id, "format": "json", "search": query,
        "limit": max(1, min(int(limit), 50)), "include": "licenses",
        "audioformat": "mp32", "audiodlformat": "mp32",
    }
    request = Request(API + "?" + urlencode(params), headers={"User-Agent": "YandexMusicDownloaderPlus/0.4"})
    try:
        with urlopen(request, timeout=timeout) as response:
            payload = json.loads(response.read().decode("utf-8"))
    except (HTTPError, URLError, TimeoutError, ValueError) as exc:
        raise ProviderError(f"Jamendo API request failed: {exc}") from exc
    if payload.get("headers", {}).get("status") != "success":
        raise ProviderError("Jamendo returned an unsuccessful API status.")
    result = []
    for track in payload.get("results", []):
        allowed = track.get("audiodownload_allowed") is True
        result.append(Candidate(
            provider="Jamendo", provider_id=str(track.get("id", "")),
            title=track.get("name", ""), artists=track.get("artist_name", ""),
            album=track.get("album_name", ""), duration_seconds=track.get("duration"),
            isrc=track.get("musicinfo", {}).get("isrc", "") if isinstance(track.get("musicinfo"), dict) else "",
            url=track.get("shareurl", ""), download_url=track.get("audiodownload", "") if allowed else "",
            download_allowed=allowed, license_url=track.get("license_ccurl", ""),
            artwork_url=track.get("album_image", ""),
        ))
    return result
