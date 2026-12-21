"""PostToolUse hook for Edit/Write: formats an edited C# file's whitespace, the same rule CI checks.

Runs `dotnet format whitespace --folder` on that one file only (a few seconds; no build). Advisory: it never
blocks. If the file had a byte-order mark or CRLF line endings, it says so, because the repository keeps
UTF-8 without a BOM and LF endings. Silent when there is nothing to say.
"""
import json
import os
import subprocess
import sys


def main() -> int:
    try:
        data = json.load(sys.stdin)
    except ValueError:
        return 0
    path = (data.get("tool_input") or {}).get("file_path") or ""
    if not path.endswith(".cs") or not os.path.isfile(path):
        return 0
    root = os.environ.get("CLAUDE_PROJECT_DIR") or data.get("cwd") or "."
    rel = os.path.relpath(path, root)
    if rel.startswith(".."):
        return 0  # outside this repository (e.g. another worktree's files are formatted by its own session)

    notes = []
    with open(path, "rb") as f:
        raw = f.read()
    if raw.startswith(b"\xef\xbb\xbf") or b"\r\n" in raw:
        with open(path, "wb") as f:
            f.write(raw.removeprefix(b"\xef\xbb\xbf").replace(b"\r\n", b"\n"))
        notes.append(f"{rel}: removed a byte-order mark or CRLF endings (the repo uses UTF-8 without BOM, LF).")

    try:
        result = subprocess.run(["dotnet", "format", "whitespace", root, "--folder", "--include", rel],
                                capture_output=True, text=True, timeout=60)
        if result.returncode != 0:
            notes.append(f"dotnet format could not format {rel}: {result.stderr.strip()[:300]}")
    except (OSError, subprocess.SubprocessError) as e:
        notes.append(f"dotnet format did not run on {rel}: {e}")

    if notes:
        print(json.dumps({"hookSpecificOutput": {"hookEventName": "PostToolUse",
                                                 "additionalContext": " ".join(notes)}}))
    return 0


if __name__ == "__main__":
    sys.exit(main())
