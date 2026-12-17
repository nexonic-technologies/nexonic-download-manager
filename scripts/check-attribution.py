#!/usr/bin/env python3
"""Verify that only people (the maintainer and real contributors) are credited in commits and files.

Real contributors may author commits under their own GitHub account. Automated accounts may author or commit only when
they are on the allowlist below, co-author trailers must name the allowlist or a person's GitHub account, and commit
messages and the pull request text may not carry a "generated with/by" credit line or a link to a tool's session.
"""
import os
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent

# The maintainer, the company and the only automated accounts allowed to author or commit.
ALLOWED = {
    "90670731+shahrukhalid@users.noreply.github.com",  # Shahrukh Khalid, maintainer
    "info@nexonictechnologies.com",  # Nexonic Technologies
    "noreply@github.com",  # commits made in the GitHub web interface
    "49699333+dependabot[bot]@users.noreply.github.com",  # dependency updates
    "41898699+github-actions[bot]@users.noreply.github.com",  # release workflows
}

TRAILER = re.compile(r"^(?:co-authored-by|authored-by|signed-off-by)\s*:\s*(.*)$", re.IGNORECASE | re.MULTILINE)
EMAIL = re.compile(r"<([^<>\s]+@[^<>\s]+)>")
GENERATED = re.compile(r"(?:generated|authored|written|created|assisted)\s+(?:with|by)\s+\[", re.IGNORECASE)
# A link back to a tool's session or chat, as tools add to pull request texts.
SESSION_LINK = re.compile(r"/code/session_\w+|/(?:chat|share|c)/[0-9a-f]{8}-[0-9a-f-]{27}", re.IGNORECASE)

SKIP_DIRS = {".git", ".gradle", ".native-cache", ".ffmpeg-cache", ".tools-cache", "build", "out", "node_modules"}


def is_automated(identity):
    return "bot" in identity.lower()


def is_person(email):
    """A person's own GitHub account (its private no-reply address), not an automated one."""
    email = email.lower()
    return email.endswith("@users.noreply.github.com") and not is_automated(email)


def outside_trailers(text):
    bad = []
    for m in TRAILER.finditer(text):
        e = EMAIL.search(m.group(1))
        email = e.group(1).lower() if e else ""
        if email not in ALLOWED and not is_person(email):
            bad.append(m.group(0).strip())
    return bad


def check_files():
    errors = []
    for root, dirs, files in os.walk(ROOT):
        dirs[:] = [d for d in dirs if d not in SKIP_DIRS]
        for name in files:
            p = Path(root) / name
            if p == Path(__file__).resolve():
                continue
            try:
                data = p.read_bytes()
            except OSError:
                continue
            if b"\x00" in data[:4096]:
                continue
            text = data.decode("utf-8", errors="ignore")
            if outside_trailers(text):
                errors.append(f"{p.relative_to(ROOT)}: contains a co-author line for someone outside the project")
    return errors


def check_commits():
    errors = []
    base = os.environ.get("GITHUB_BASE_REF")
    rev_range = f"origin/{base}..HEAD" if base else "origin/main..HEAD"
    try:
        res = subprocess.run(
            ["git", "-C", str(ROOT), "log", rev_range, "--format=%H%x00%ae%x00%ce%x00%B%x1e"],
            capture_output=True, text=True, check=False,
        )
    except OSError:
        return errors
    if res.returncode != 0 or not res.stdout.strip():
        return errors
    for rec in res.stdout.split("\x1e"):
        rec = rec.strip()
        if rec.count("\x00") < 3:
            continue
        sha, author, committer, body = rec.split("\x00", 3)
        for who in (author.lower(), committer.lower()):
            if who not in ALLOWED and is_automated(who):
                errors.append(f"commit {sha[:8]}: {who} is an automated account outside the project")
        if outside_trailers(body) or GENERATED.search(body):
            errors.append(f"commit {sha[:8]}: credits someone outside the project")
    return errors


def check_pull_request():
    """The pull request's own text (CI passes it in PR_BODY): no co-author lines, "generated with" credits or session links."""
    body = os.environ.get("PR_BODY") or ""
    if outside_trailers(body) or GENERATED.search(body) or SESSION_LINK.search(body):
        return ["the pull request text credits someone outside the project; edit it and run the checks again"]
    return []


def main():
    errors = check_files() + check_commits() + check_pull_request()
    if errors:
        for e in errors:
            print(f"Attribution check failed: {e}", file=sys.stderr)
        sys.exit(1)
    print("Attribution check passed (human authorship only).")


if __name__ == "__main__":
    main()
