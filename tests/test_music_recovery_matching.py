import unittest
from tools.backends.music_recovery.models import TrackQuery, Candidate
from tools.backends.music_recovery.matching import score_candidate, rank_candidates


class MatchingTests(unittest.TestCase):
    def test_exact_metadata_ranks_high(self):
        q = TrackQuery("Example Song", "Example Artist", "Example Album", 220, "USABC123")
        c = Candidate("test", "1", "Example Song", "Example Artist", "Example Album", 220, "USABC123")
        self.assertGreaterEqual(score_candidate(q, c), 95)

    def test_wrong_version_penalized(self):
        q = TrackQuery("Song", "Artist", duration_seconds=200, version="studio")
        exact = Candidate("test", "1", "Song", "Artist", duration_seconds=200)
        live = Candidate("test", "2", "Song Live", "Artist", duration_seconds=260, version="live")
        ranked = rank_candidates(q, [live, exact])
        self.assertEqual(ranked[0].provider_id, "1")
        self.assertLess(live.score, exact.score)

    def test_isrc_mismatch_penalizes_candidate(self):
        query = TrackQuery("Song", "Artist", isrc="ISRC-A")
        matching = Candidate("test", "1", "Song", "Artist", isrc="ISRC-A")
        conflicting = Candidate("test", "2", "Song", "Artist", isrc="ISRC-B")
        self.assertGreater(score_candidate(query, matching), score_candidate(query, conflicting))

    def test_variant_tag_detection_uses_word_boundaries(self):
        query = TrackQuery("Olive Song", "Artist")
        ordinary = Candidate("test", "1", "Olive Song", "Artist")
        tagged = Candidate("test", "2", "Olive Song Live", "Artist")
        self.assertGreater(score_candidate(query, ordinary), score_candidate(query, tagged))

    def test_download_permission_is_separate_from_score(self):
        c = Candidate("test", "1", "Song", download_allowed=False, download_url="")
        score_candidate(TrackQuery("Song"), c)
        self.assertFalse(c.download_allowed)
        self.assertEqual(c.download_url, "")


if __name__ == "__main__":
    unittest.main()
