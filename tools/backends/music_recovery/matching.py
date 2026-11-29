"""Conservative track candidate scoring. Exact versions are preferred; variants are penalized."""
import re
from difflib import SequenceMatcher
from .models import TrackQuery, Candidate

_VARIANTS = {"live", "remix", "remastered", "instrumental", "karaoke", "cover", "acoustic", "demo", "extended", "radio edit", "sped up", "slowed"}


def normalize(value):
    value = (value or "").casefold().replace("&", " and ")
    value = re.sub(r"[^\\w]+", " ", value, flags=re.UNICODE)
    return " ".join(value.split())


def _similarity(a, b):
    a, b = normalize(a), normalize(b)
    if not a or not b:
        return 0.0
    return SequenceMatcher(None, a, b).ratio()


def _variants(value):
    joined = " " + " ".join(normalize(value).split()) + " "
    return {tag for tag in _VARIANTS if " " + tag + " " in joined}


def score_candidate(query: TrackQuery, candidate: Candidate):
    """Return score 0..100 and explainable reasons. Scores are search ranking, not rights checks."""
    score = 0.0
    reasons = []
    title = _similarity(query.title, candidate.title)
    score += title * 45
    reasons.append(f"title {title:.0%}")
    artist = _similarity(query.artists, candidate.artists)
    if query.artists:
        score += artist * 30
        reasons.append(f"artist {artist:.0%}")
    album = _similarity(query.album, candidate.album)
    if query.album and candidate.album:
        score += album * 8
        reasons.append(f"album {album:.0%}")
    if query.isrc and candidate.isrc:
        if normalize(query.isrc) == normalize(candidate.isrc):
            score += 17
            reasons.append("ISRC exact +17")
        else:
            score -= 12
            reasons.append("ISRC mismatch -12")
    if query.duration_seconds and candidate.duration_seconds:
        diff = abs(query.duration_seconds - candidate.duration_seconds)
        if diff <= 2:
            score += 12
            reasons.append("duration within 2s +12")
        elif diff <= 5:
            score += 8
            reasons.append("duration within 5s +8")
        elif diff <= 12:
            score += 3
            reasons.append("duration within 12s +3")
        else:
            score -= min(18, diff / 2)
            reasons.append(f"duration differs {diff}s")
    qv, cv = _variants(query.version or query.title), _variants(candidate.version or candidate.title)
    missing = qv - cv
    extra = cv - qv
    if missing:
        score -= 15 * len(missing)
        reasons.append("candidate missing version tags: " + ", ".join(sorted(missing)))
    if extra:
        score -= 15 * len(extra)
        reasons.append("unexpected version tags: " + ", ".join(sorted(extra)))
    candidate.score = round(max(0.0, min(100.0, score)), 2)
    candidate.score_reasons = reasons
    return candidate.score


def rank_candidates(query, candidates):
    return sorted(candidates, key=lambda item: score_candidate(query, item), reverse=True)
