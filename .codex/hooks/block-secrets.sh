#!/usr/bin/env bash
f=$(jq -r '.tool_input.file_path // empty')
case "$f" in
  *appsettings.Local.json|*/.env|*/.env.*)
    echo "Blocked: secret file ($f). Sửa tay, không để agent đụng." >&2; exit 2;;
esac
