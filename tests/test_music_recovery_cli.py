import io
import json
import unittest
from contextlib import redirect_stdout
from unittest.mock import patch


class RecoveryCliTests(unittest.TestCase):
    @patch("tools.backends.music_recovery.search_cli.audius.search")
    @patch("tools.backends.music_recovery.search_cli.jamendo.search")
    def test_cli_json_output_and_provider_calls(self, jamendo_search, audius_search):
        from tools.backends.music_recovery import search_cli
        jamendo_search.return_value = []
        audius_search.return_value = []
        output = io.StringIO()
        with redirect_stdout(output):
            exit_code = search_cli.main(["--title", "Test Song", "--artists", "Test Artist"])
        self.assertEqual(exit_code, 2)
        parsed = json.loads(output.getvalue())
        self.assertEqual(parsed["query"]["title"], "Test Song")
        self.assertEqual(parsed["results"], [])
        jamendo_search.assert_called_once()
        audius_search.assert_called_once()


if __name__ == "__main__":
    unittest.main()
