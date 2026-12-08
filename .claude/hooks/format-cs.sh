#!/usr/bin/env bash
f=$(jq -r '.tool_input.file_path // empty')
[[ "$f" == *.cs ]] || exit 0
cd "$CLAUDE_PROJECT_DIR" && dotnet format code/ErpChatbot.sln --include "$f" --no-restore >/dev/null 2>&1 || true
