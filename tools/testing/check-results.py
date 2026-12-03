#!/usr/bin/env python3
"""Validate verifier/collector outputs; summarize measured production coverage only."""
import argparse
import json
import os
from pathlib import Path
import sys
import xml.etree.ElementTree as ET


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--minimum-line", type=float, default=0)
    arguments = parser.parse_args()
    if not 0 <= arguments.minimum_line <= 100:
        raise ValueError("Minimum line coverage must be between 0 and 100")
    root = arguments.directory
    results = json.loads((root / "results.json").read_text(encoding="utf-8-sig"))
    cases = results["Tests"]
    failed = sum(not case["Passed"] for case in cases)
    if not cases or results["Total"] != len(cases) or results["Failed"] != failed:
        raise ValueError("Missing or inconsistent verifier results")
    junit = ET.parse(root / "results.junit.xml").getroot()
    if int(junit.attrib["tests"]) != len(cases) or int(junit.attrib["failures"]) != failed:
        raise ValueError("JUnit/JSON outcome mismatch")
    coverage = ET.parse(root / "coverage.cobertura.xml").getroot()
    packages = coverage.findall("./packages/package")
    if not packages or any("DeviceCompanion" not in package.attrib["name"] for package in packages):
        raise ValueError("Coverage must include only the production DeviceCompanion assembly")
    lines = int(coverage.attrib["lines-valid"])
    covered = int(coverage.attrib["lines-covered"])
    if lines <= 0 or not 0 < covered <= lines:
        raise ValueError("Collector produced empty or invalid production coverage")
    summary = (f"## {results['Platform']} regression results\n\n"
               f"{len(cases) - failed} passed; {failed} failed.\n\n"
               f"Production line coverage: {covered}/{lines} ({100 * covered / lines:.2f}%).\n\n"
               "Coverage is managed-code execution, not physical-device or native-syscall validation.\n")
    branches = int(coverage.attrib.get("branches-valid", 0))
    if branches:
        hit = int(coverage.attrib["branches-covered"])
        summary += f"\nProduction branch coverage: {hit}/{branches} ({100 * hit / branches:.2f}%).\n"
    print(summary)
    if os.environ.get("GITHUB_STEP_SUMMARY"):
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as stream:
            stream.write(summary)
    if covered * 100 < lines * arguments.minimum_line:
        print(f"Line coverage below required {arguments.minimum_line:g}%", file=sys.stderr)
        return 1
    return 1 if failed else 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, ValueError, KeyError, ET.ParseError) as error:
        print(f"Invalid verification artifacts: {error}", file=sys.stderr)
        sys.exit(1)
