#!/usr/bin/env python3
"""Require a DCO 1.1 sign-off on every non-merge commit after --base."""
import argparse
import re
import subprocess
import sys

SIGNOFF = re.compile(r"^Signed-off-by: .+ <[^<>@\s]+@[^<>\s]+>$", re.MULTILINE)
# Automated dependency updates cannot certify the DCO; humans review those pull requests.
BOT_AUTHOR = "dependabot[bot]"


def git(*arguments):
    result = subprocess.run(["git", *arguments], capture_output=True, text=True)
    if result.returncode != 0:
        raise RuntimeError(result.stderr.strip() or "git " + " ".join(arguments) + " failed")
    return result.stdout


def unsigned_commits(base):
    problems = []
    checked = 0
    for sha in git("rev-list", "--reverse", base + "..HEAD").split():
        parents = git("rev-list", "--parents", "-n", "1", sha).split()[1:]
        if len(parents) > 1:
            continue  # Merge commits are exempt: their content is already signed.
        if git("show", "-s", "--format=%an", sha).strip() == BOT_AUTHOR:
            continue  # Bot-authored dependency commits are exempt.
        checked += 1
        if not SIGNOFF.search(git("show", "-s", "--format=%B", sha)):
            problems.append(sha)
    return checked, problems


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", required=True, help="Commit whose descendants must be signed off.")
    arguments = parser.parse_args()
    try:
        checked, problems = unsigned_commits(arguments.base)
    except (OSError, RuntimeError) as error:
        print("DCO check failed: " + str(error), file=sys.stderr)
        return 2
    for sha in problems:
        print("Missing Signed-off-by: " + sha, file=sys.stderr)
    if problems:
        print("Every commit must end with 'Signed-off-by: Real Name <email>'. Use: git commit -s", file=sys.stderr)
        return 1
    print("DCO sign-off present on " + str(checked) + " commit(s).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
