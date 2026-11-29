# Multi-provider music recovery (initial backend)

This package begins the multi-source recovery feature as a provider-neutral metadata-search layer.

## First providers
- **Jamendo**: catalog search. Configure `YMDPLUS_JAMENDO_CLIENT_ID` with an API client ID. Candidate download URLs are only exposed when the response explicitly reports `audiodownload_allowed=true`; license URL is retained.
- **Audius**: public catalog search. Optional `YMDPLUS_AUDIUS_API_KEY` improves API access. Candidate download is marked only when the API reports `is_downloadable` or `downloadable` true.

## Normalized records and matching
Providers return `Candidate` records. `TrackQuery` holds the source track metadata. `rank_candidates` ranks by title, artist, album, ISRC, duration and version tags and attaches explainable score reasons.

Scores are only a search ranking (0-100), not proof of identity, permission, license compatibility, or audio quality. The WPF failed-track view can search both providers, show result metadata and scoring reasons, and open the provider page for manual inspection. This initial milestone does not automatically download audio.

## Diagnostic CLI

From the repository checkout:

```powershell
python -m tools.backends.music_recovery.search_cli --title "Song title" --artists "Artist name"
```

## Offline tests

```powershell
python -m unittest discover -s tests -v
```

Nine offline tests cover metadata ranking, version/ISRC conflicts, provider permission flags, API-key headers, JSON CLI behavior and missing Jamendo credentials. The same test suite is configured in the Windows installer workflow.
