"""CLI for provider catalog searches. Outputs JSON and performs no audio downloads."""
import argparse
import json
import sys
from .models import TrackQuery
from .matching import rank_candidates
from . import jamendo, audius


def main(argv=None):
    parser = argparse.ArgumentParser(description="Search permitted music catalogs for recovery candidates.")
    parser.add_argument("--title", required=True)
    parser.add_argument("--artists", default="")
    parser.add_argument("--album", default="")
    parser.add_argument("--duration", type=int)
    parser.add_argument("--isrc", default="")
    parser.add_argument("--version", default="")
    parser.add_argument("--providers", default="jamendo,audius", help="comma-separated provider names")
    parser.add_argument("--limit", type=int, default=20)
    args = parser.parse_args(argv)
    query = TrackQuery(args.title, args.artists, args.album, args.duration, args.isrc, args.version)
    text = " ".join(x for x in (args.artists, args.title, args.version) if x).strip()
    candidates, errors = [], {}
    for provider in [x.strip().lower() for x in args.providers.split(",") if x.strip()]:
        try:
            if provider == "jamendo":
                candidates.extend(jamendo.search(text, limit=args.limit))
            elif provider == "audius":
                candidates.extend(audius.search(text, limit=args.limit))
            else:
                errors[provider] = "Unknown provider"
        except Exception as exc:
            errors[provider] = f"{type(exc).__name__}: {exc}"
    ranked = rank_candidates(query, candidates)
    print(json.dumps({"query": vars(query), "results": [x.to_dict() for x in ranked], "provider_errors": errors},
                     ensure_ascii=False, indent=2))
    return 0 if candidates else 2


if __name__ == "__main__":
    sys.exit(main())
