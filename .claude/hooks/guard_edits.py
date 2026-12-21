"""PreToolUse hook for Edit/Write/NotebookEdit: blocks edits to files that must not be changed by hand.

Blocking (exit 2, reason to Claude):
- the theme files generated from docs/design-system (regenerate them instead);
- the golden saves in tests/golden (old saves that must keep loading);
- secret-looking files (.env, keys, certificates).
Reads the hook's JSON from stdin; prints nothing when the edit is fine.
"""
import json
import re
import sys

GENERATED = re.compile(r"src/Clubhouse\.Desktop/Theme/(Tokens|Icons|Typography)\.axaml$")
GOLDEN = re.compile(r"(^|/)tests/golden/.+\.db$")
SECRET = re.compile(r"(^|/)(\.env(\..+)?|.+\.(pfx|p12|pem|key|snk))$")


def main() -> int:
    try:
        data = json.load(sys.stdin)
    except ValueError:
        return 0
    path = (data.get("tool_input") or {}).get("file_path") or (data.get("tool_input") or {}).get("notebook_path") or ""
    path = path.replace("\\", "/")
    if GENERATED.search(path):
        print("This theme file is generated from docs/design-system. Edit tokens.json or icons.json there, then run "
              "CLUBHOUSE_UPDATE_DESIGN=1 dotnet test tests/Clubhouse.Desktop.Tests to regenerate it.", file=sys.stderr)
        return 2
    if GOLDEN.search(path):
        print("Golden saves in tests/golden are saves from older versions that must keep loading. Don't change them; "
              "add a new golden save instead (see tests/golden/README.md).", file=sys.stderr)
        return 2
    if SECRET.search(path):
        print("This looks like a secrets or key file. Don't create or edit it from an agent session; ask the owner.",
              file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
