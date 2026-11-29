# Multi-provider music recovery (initial backend)

This package begins the multi-source recovery feature as a provider-neutral metadata-search layer.

## First providers
- **Jamendo**: catalog search. Configure `YMDPLUS_JAMENDO_CLIENT_ID` with an API client ID. Candidate download URLs are only exposed when the response explicitly reports `audiodownload_allowed=true`; license URL is retained.
- **Audius**: public catalog search. Optional `YMDPLUS_AUDIUS_API_KEY` improves API access. Candidate download is marked only when the API reports `is_downloadable` or `downloadable` true. The download URL is a documented API endpoint, not a stream extraction.

## Normalized records and matching
Providers return `Candidate` records. `TrackQuery` holds the source track metadata. `rank_candidates` ranks by title, artist, album, ISRC, duration and version tags and attaches explainable score reasons.

Scores are only a search ranking (0-100), not proof of identity, permission, license compatibility, or audio quality. The next integration step is a user-facing candidate review and a download/import stage with staging, audio verification and quarantine.

## Run tests
From repository root:

```powershell
python -m unittest tests.test_music_recovery_matching -v
```

This initial implementation does not automatically download any audio.
