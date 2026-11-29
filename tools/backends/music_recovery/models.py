"""Shared metadata contracts for recovery providers."""
from dataclasses import dataclass, asdict
from typing import Optional


@dataclass
class TrackQuery:
    title: str
    artists: str = ""
    album: str = ""
    duration_seconds: Optional[int] = None
    isrc: str = ""
    version: str = ""


@dataclass
class Candidate:
    provider: str
    provider_id: str
    title: str
    artists: str = ""
    album: str = ""
    duration_seconds: Optional[int] = None
    isrc: str = ""
    version: str = ""
    url: str = ""
    download_url: str = ""
    download_allowed: bool = False
    license_url: str = ""
    artwork_url: str = ""
    score: float = 0.0
    score_reasons: list = None

    def to_dict(self):
        result = asdict(self)
        result["score_reasons"] = list(self.score_reasons or [])
        return result
