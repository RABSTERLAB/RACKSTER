import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
GENERATOR = ROOT / "installer" / "generate-wxs.py"
ICON = ROOT / "src" / "Rackster.App" / "assets" / "app.ico"
NS = {"w": "http://wixtoolset.org/schemas/v4/wxs"}


class DramPackagingTests(unittest.TestCase):
    def generate(self, payload, output):
        return subprocess.run(
            [sys.executable, str(GENERATOR), str(payload), str(output),
             "1.0.2", str(ICON)],
            capture_output=True, text=True,
        )

    def test_missing_empty_and_present_dram_library(self):
        with tempfile.TemporaryDirectory() as work:
            base = Path(work)
            payload = base / "payload"
            payload.mkdir()
            (payload / "Rackster.exe").write_bytes(b"test app")
            output = base / "test.wxs"
            dll = payload / "rackster_dram.dll"

            for label in ("missing", "empty"):
                with self.subTest(label=label):
                    if label == "empty":
                        dll.touch()
                    result = self.generate(payload, output)
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn("required native DRAM counter", result.stdout)
                    self.assertFalse(output.exists())

            # A fixture is sufficient to verify WiX manifest generation.
            dll.write_bytes(b"fixture: native payload")
            result = self.generate(payload, output)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            files = ET.parse(output).findall(".//w:File", NS)
            dram = [f for f in files if f.attrib["Source"].endswith("\\rackster_dram.dll")]
            self.assertEqual(len(dram), 1)


if __name__ == "__main__":
    unittest.main()
