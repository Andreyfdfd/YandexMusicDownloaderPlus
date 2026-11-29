"""Multi-provider music search and strict metadata matching.

Providers return metadata candidates. This package never downloads protected streams.
Only candidates with provider-declared download permission may expose a download URL.
"""
from .matching import score_candidate, rank_candidates
from .models import TrackQuery, Candidate

__all__ = ["TrackQuery", "Candidate", "score_candidate", "rank_candidates"]
