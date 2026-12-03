"""Isolated DCO contract tests; create their own temporary repositories."""
from pathlib import Path
import os
import subprocess
import sys
import tempfile
import unittest

SCRIPT = str(Path(__file__).with_name('check-dco.py'))
SIGNED_BY = 'Signed-off-by: Real Name <real.name@example.com>'


def signed(subject):
    return subject + '\n\n' + SIGNED_BY + '\n'


class DcoCheckTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.repository = Path(self.directory.name)
        self.git('init', '--quiet', '--initial-branch=main')
        self.base = self.commit('Initial')

    def tearDown(self):
        self.directory.cleanup()

    def environment(self):
        return dict(os.environ, GIT_AUTHOR_NAME='Real Name', GIT_AUTHOR_EMAIL='real.name@example.com',
                    GIT_COMMITTER_NAME='Real Name', GIT_COMMITTER_EMAIL='real.name@example.com',
                    GIT_CONFIG_NOSYSTEM='1', HOME=str(self.repository))

    def git(self, *arguments):
        return subprocess.run(['git', *arguments], cwd=self.repository, env=self.environment(), capture_output=True,
                              text=True, check=True).stdout

    def commit(self, subject, message=None):
        """Create an empty commit; each default message is unique so hashes cannot collide."""
        message = signed(subject) if message is None else message
        self.git('commit', '--quiet', '--allow-empty', '--cleanup=verbatim', '-m', message)
        return self.git('rev-parse', 'HEAD').strip()

    def check(self, base):
        return subprocess.run([sys.executable, SCRIPT, '--base', base], cwd=self.repository,
                              capture_output=True, text=True)

    def test_signed_commit_passes(self):
        self.commit('Signed change')
        result = self.check(self.base)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn('1 commit', result.stdout)

    def test_missing_signoff_fails_with_sha(self):
        unsigned = self.commit('Unsigned change', 'Unsigned change\n')
        result = self.check(self.base)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn(unsigned, result.stderr)

    def test_malformed_email_fails(self):
        self.commit('Malformed change', 'Malformed change\n\nSigned-off-by: Real Name <not-an-email>\n')
        result = self.check(self.base)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)

    def test_multiple_commits_reports_only_offenders(self):
        self.commit('Signed first')
        unsigned = self.commit('Unsigned second', 'Unsigned second\n')
        self.commit('Signed third')
        result = self.check(self.base)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn(unsigned, result.stderr)
        self.assertNotIn('DCO sign-off present', result.stdout)

    def test_merge_commit_is_skipped(self):
        self.git('checkout', '--quiet', '-b', 'topic')
        self.commit('Topic work')
        self.git('checkout', '--quiet', 'main')
        self.commit('Main work')
        subprocess.run(['git', 'merge', '--quiet', '--no-ff', '--no-edit', '--message', 'Merge topic', 'topic'],
                       cwd=self.repository, env=self.environment(), capture_output=True, text=True, check=True)
        result = self.check(self.base)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn('2 commit', result.stdout)

    def test_missing_or_unknown_base_fails_with_two(self):
        result = subprocess.run([sys.executable, SCRIPT, '--base', 'does-not-exist'], cwd=self.repository,
                                capture_output=True, text=True)
        self.assertEqual(2, result.returncode, result.stdout + result.stderr)
        result = subprocess.run([sys.executable, SCRIPT], cwd=self.repository, capture_output=True, text=True)
        self.assertEqual(2, result.returncode)


if __name__ == '__main__':
    unittest.main()
