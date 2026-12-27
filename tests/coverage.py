#!/usr/bin/env python3
"""Summarize one project's coverage report and enforce its threshold.

Reads the native report each toolchain already writes and prints one line of
line coverage; exits 1 when it is below the threshold. Supported inputs:

  cobertura  C# agent, from `dotnet test --collect:"XPlat Code Coverage"`
  jacoco     Android unit tests, from `./gradlew :app:jacocoDebugUnitTestReport`
  python     `coverage json` output for the Python tools
  v8         the Playwright JS coverage JSON written by tools/ui-tests/coverage.js

Usage (from the repository root):
  python tests/coverage.py --kind cobertura --file <coverage.cobertura.xml> --threshold 100 --name agent
"""
import argparse
import json
import sys
import xml.etree.ElementTree as ET


def _ratio(covered, total):
    return 1.0 if total == 0 else covered / total


def cobertura(path):
    """Line coverage of a Cobertura XML: sum over classes of their line elements."""
    root = ET.parse(path).getroot()
    covered = total = 0
    per_file = {}
    for cls in root.iter("class"):
        lines = cls.findall("lines/line")
        if not lines:
            continue
        hit = sum(1 for line in lines if int(line.get("hits", "0")) > 0)
        name = cls.get("filename") or cls.get("name") or "?"
        entry = per_file.setdefault(name, [0, 0])
        entry[0] += hit
        entry[1] += len(lines)
        covered += hit
        total += len(lines)
    return covered, total, per_file


def jacoco(path):
    """Line coverage of a JaCoCo XML report: its LINE counter, and per class."""
    root = ET.parse(path).getroot()
    covered = total = 0
    per_file = {}
    for counter in root.findall("counter"):
        if counter.get("type") == "LINE":
            covered += int(counter.get("covered", "0"))
            total += int(counter.get("covered", "0")) + int(counter.get("missed", "0"))
    for pkg in root.findall("package"):
        for cls in pkg.findall("class"):
            for counter in cls.findall("counter"):
                if counter.get("type") != "LINE":
                    continue
                hit = int(counter.get("covered", "0"))
                miss = int(counter.get("missed", "0"))
                name = (pkg.get("name") or "") + "/" + (cls.get("name") or "?")
                per_file[name] = [hit, hit + miss]
    return covered, total, per_file


def python(path):
    """Line coverage of `coverage json` output."""
    data = json.load(open(path, encoding="utf-8"))
    covered = total = 0
    per_file = {}
    for name, files in data.get("files", {}).items():
        summary = files.get("summary", {})
        hit = int(summary.get("covered_lines", 0))
        all_lines = int(summary.get("num_statements", 0))
        per_file[name] = [hit, all_lines]
        covered += hit
        total += all_lines
    return covered, total, per_file


def v8(path):
    """Line coverage of the UI JSON: { file: { total, covered } } written by tools/ui-tests/coverage.js."""
    data = json.load(open(path, encoding="utf-8"))
    covered = total = 0
    per_file = {}
    for name, entry in data.get("files", {}).items():
        hit = int(entry.get("covered", 0))
        all_lines = int(entry.get("total", 0))
        per_file[name] = [hit, all_lines]
        covered += hit
        total += all_lines
    return covered, total, per_file


KINDS = {"cobertura": cobertura, "jacoco": jacoco, "python": python, "v8": v8}


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--kind", required=True, choices=sorted(KINDS))
    ap.add_argument("--file", required=True, help="the project's native coverage report")
    ap.add_argument("--threshold", type=float, required=True, help="minimum line coverage, in percent")
    ap.add_argument("--name", default="coverage", help="project label in the summary line")
    ap.add_argument("--worst", type=int, default=10, help="how many low-coverage files to list")
    args = ap.parse_args(argv)

    try:
        covered, total, per_file = KINDS[args.kind](args.file)
    except (OSError, ET.ParseError, ValueError, KeyError) as exc:
        print(f"FAIL {args.name}: cannot read {args.file}: {exc}")
        return 1
    if total == 0:
        print(f"FAIL {args.name}: {args.file} has no lines to measure (nothing ran?)")
        return 1

    pct = 100.0 * _ratio(covered, total)
    ok = pct + 1e-9 >= args.threshold
    print(f"{'PASS' if ok else 'FAIL'} {args.name}: {pct:.2f}% line coverage "
          f"({covered}/{total}) against {args.threshold:g}%")
    if not ok:
        worst = sorted(
            ((name, hit, all_lines) for name, (hit, all_lines) in per_file.items() if all_lines > hit),
            key=lambda row: (row[2] - row[1]), reverse=True)[:args.worst]
        for name, hit, all_lines in worst:
            print(f"    {name}: {all_lines - hit} uncovered lines ({hit}/{all_lines})")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
