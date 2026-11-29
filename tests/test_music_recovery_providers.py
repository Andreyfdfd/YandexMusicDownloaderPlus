import json
import unittest
from unittest.mock import patch
from io import BytesIO

from tools.backends.music_recovery import jamendo, audius


class MockResponse(BytesIO):
    def __enter__(self):
        return self
    def __exit__(self, *args):
        self.close()


class ProviderTests(unittest.TestCase):
    @patch("tools.backends.music_recovery.jamendo.urlopen")
    def test_jamendo_permission_is_enforced(self, mocked):
        payload = {"headers": {"status": "success"}, "results": [
            {"id": 42, "name": "Allowed", "artist_name": "Artist", "duration": 120,
             "audiodownload_allowed": True, "audiodownload": "https://download.test/42",
             "license_ccurl": "https://creativecommons.org/licenses/by/4.0/"},
            {"id": 43, "name": "Not allowed", "artist_name": "Artist", "duration": 90,
             "audiodownload_allowed": False, "audiodownload": "https://download.test/43"}
        ]}
        mocked.return_value = MockResponse(json.dumps(payload).encode())
        candidates = jamendo.search("test", client_id="fake")
        self.assertEqual(len(candidates), 2)
        self.assertTrue(candidates[0].download_allowed)
        self.assertEqual(candidates[0].download_url, "https://download.test/42")
        self.assertFalse(candidates[1].download_allowed)
        self.assertEqual(candidates[1].download_url, "")
        self.assertTrue(candidates[0].license_url)

    @patch("tools.backends.music_recovery.audius.urlopen")
    def test_audius_maps_downloadable_and_isrc_and_key_header(self, mocked):
        payload = {"status": "success", "data": [
            {"id": "abc", "title": "Title", "duration": 180, "isrc": "US123",
             "is_downloadable": True, "permalink": "https://audius.co/artist/title",
             "user": {"name": "Artist"}, "artwork": {"150x150": "https://art.test/a"}},
            {"id": "def", "title": "Preview", "duration": 20,
             "is_downloadable": False, "user": {"name": "Other"}}
        ]}
        mocked.return_value = MockResponse(json.dumps(payload).encode())
        candidates = audius.search("test", api_key="fake-key")
        self.assertEqual(len(candidates), 2)
        request = mocked.call_args.args[0]
        self.assertEqual(request.headers.get("X-api-key"), "fake-key")
        self.assertEqual(candidates[0].isrc, "US123")
        self.assertTrue(candidates[0].download_allowed)
        self.assertIn("/abc/download", candidates[0].download_url)
        self.assertFalse(candidates[1].download_allowed)
        self.assertEqual(candidates[1].download_url, "")

    def test_jamendo_requires_client_id(self):
        with patch.dict("os.environ", {}, clear=True):
            with self.assertRaises(jamendo.ProviderError):
                jamendo.search("song", client_id="")


if __name__ == "__main__":
    unittest.main()
