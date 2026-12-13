"""Chatterbox wrapper, with a stand-in model: a reference voice never carries over, and long lines are split."""

import os
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(HERE))
os.environ.setdefault("VOICE_ENGINES", "kokoro")
os.environ.setdefault("VOICE_DATA_DIR", tempfile.mkdtemp(prefix="voice-test-"))

import numpy as np  # noqa: E402

import main  # noqa: E402


class _Audio:
    def squeeze(self):
        return self

    def cpu(self):
        return self

    def numpy(self):
        return np.ones(2400, dtype=np.float32)


class _Model:
    """Like the real one, keeps whichever voice it was last given."""

    sr = 24000

    def __init__(self):
        self.conds = "built-in"
        self.spoken = []

    def prepare_conditionals(self, path):
        self.conds = "reference"

    def generate(self, text):
        self.spoken.append((self.conds, text))
        return _Audio()


class ChatterboxWrapper(unittest.TestCase):
    def setUp(self):
        self.model = _Model()
        self.engine = main.Chatterbox()
        self.engine._load = lambda: self.model
        folder = main.DATA / "references"
        folder.mkdir(parents=True, exist_ok=True)
        (folder / "c1-a9.wav").write_bytes(b"RIFF")
        self.addCleanup((folder / "c1-a9.wav").unlink, True)

    def speak(self, text, reference=None):
        return self.engine.speak(main.SpeakRequest(engine="chatterbox", text=text, reference=reference))

    def test_a_reference_voice_is_not_used_for_the_next_request(self):
        self.speak("Cloned line.", reference="c1-a9")
        self.speak("Ordinary line.")
        self.assertEqual([v for v, _ in self.model.spoken], ["reference", "built-in"])
        self.assertEqual(self.model.conds, "built-in")

    def test_a_long_line_is_spoken_in_short_pieces_without_losing_words(self):
        text = "Hello, this is Atlas with a short status update. " + "I am active and working " * 8 + "today. That is my update."
        audio, sr, _ = self.speak(text)
        pieces = [t for _, t in self.model.spoken]
        self.assertGreater(len(pieces), 2)
        self.assertTrue(all(len(p) <= 80 for p in pieces), pieces)
        self.assertEqual(" ".join(pieces).split(), text.split())
        self.assertGreater(audio.size, 2400 * len(pieces) - 1)


if __name__ == "__main__":
    unittest.main()
