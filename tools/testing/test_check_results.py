"""Isolated report-contract tests; do not execute application/device code."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


class CoverageGateTests(unittest.TestCase):
    def test_boundary_and_outcome(self):
        with tempfile.TemporaryDirectory() as root:
            path = Path(root)
            (path / 'results.json').write_text(json.dumps({'Platform': 'Fixture', 'Total': 1, 'Failed': 0, 'Tests': [{'Passed': True}]}))
            (path / 'results.junit.xml').write_text('<testsuite tests="1" failures="0"/>')
            for covered, minimum, expected in [(90, 90, 0), (89, 90, 1), (90, 91, 1), (0, 0, 1)]:
                (path / 'coverage.cobertura.xml').write_text(f'<coverage lines-valid="100" lines-covered="{covered}"><packages><package name="HrebosCompanion"/></packages></coverage>')
                result = subprocess.run([sys.executable, str(Path(__file__).with_name('check-results.py')), root, '--minimum-line', str(minimum)], capture_output=True, text=True)
                self.assertEqual(expected, result.returncode, result.stdout + result.stderr)
            (path / 'results.json').write_text(json.dumps({'Platform': 'Fixture', 'Total': 1, 'Failed': 1, 'Tests': [{'Passed': False}]}))
            (path / 'results.junit.xml').write_text('<testsuite tests="1" failures="1"/>')
            (path / 'coverage.cobertura.xml').write_text('<coverage lines-valid="100" lines-covered="100"><packages><package name="HrebosCompanion"/></packages></coverage>')
            result = subprocess.run([sys.executable, str(Path(__file__).with_name('check-results.py')), root], capture_output=True, text=True)
            self.assertEqual(1, result.returncode, 'Full coverage cannot hide failed tests')


if __name__ == '__main__':
    unittest.main()
