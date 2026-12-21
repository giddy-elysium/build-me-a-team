"""PreToolUse hook for Bash/PowerShell: guards git and file operations that are hard to undo.

- Blocks (deny) committing or pushing while main is checked out: work goes on feature branches (AGENTS.md).
- Asks the user first for history rewrites and deletions: force-push, reset --hard, branch -D,
  clean -f, worktree remove, and recursive deletes.
Anything else passes without output.
"""
import json
import os
import re
import subprocess
import sys

ASK = [
    (r"\bgit\b[^\n;|&]*\bpush\b[^\n;|&]*(--force\b|--force-with-lease\b|\s-f\b|\s\+\S)", "force-push rewrites history on the remote"),
    (r"\bgit\b[^\n;|&]*\breset\b[^\n;|&]*--hard\b", "reset --hard discards uncommitted work"),
    (r"\bgit\b[^\n;|&]*\bbranch\b[^\n;|&]*\s-D\b", "branch -D deletes a branch even if it is not merged"),
    (r"\bgit\b[^\n;|&]*\bclean\b[^\n;|&]*\s-\w*f", "git clean deletes untracked files"),
    (r"\bgit\b[^\n;|&]*\bworktree\s+remove\b", "removing a worktree deletes its folder"),
    (r"\bgit\b[^\n;|&]*\bpush\b[^\n;|&]*(--delete\b|\s:\S)", "this deletes a remote branch"),
    (r"\brm\s+-\w*r\w*f|\brm\s+-\w*f\w*r|Remove-Item\b[^\n;|]*-Recurse", "a recursive delete"),
]


def current_branch(cwd: str) -> str:
    try:
        out = subprocess.run(["git", "-C", cwd, "rev-parse", "--abbrev-ref", "HEAD"],
                             capture_output=True, text=True, timeout=5)
        return out.stdout.strip()
    except (OSError, subprocess.SubprocessError):
        return ""


def decide(decision: str, reason: str) -> None:
    print(json.dumps({"hookSpecificOutput": {"hookEventName": "PreToolUse",
                                             "permissionDecision": decision,
                                             "permissionDecisionReason": reason}}))


def main() -> int:
    try:
        data = json.load(sys.stdin)
    except ValueError:
        return 0
    command = (data.get("tool_input") or {}).get("command") or ""
    if not command:
        return 0

    if re.search(r"\bgit\b[^\n;|&]*\b(commit|push)\b", command):
        # `git -C <dir> commit` acts on <dir>; otherwise on the session's folder.
        named = re.search(r"\bgit\s+-C\s+(\"[^\"]+\"|'[^']+'|\S+)", command)
        cwd = named.group(1).strip("\"'") if named else (data.get("cwd") or os.environ.get("CLAUDE_PROJECT_DIR") or ".")
        if current_branch(cwd) == "main":
            decide("deny", "main is checked out. Commit and push on a feature/<topic> branch instead (AGENTS.md).")
            return 0

    for pattern, why in ASK:
        if re.search(pattern, command):
            decide("ask", f"Hard to undo: {why}. Confirm this is intended.")
            return 0
    return 0


if __name__ == "__main__":
    sys.exit(main())
