#!/usr/bin/env bash
# Prints the version being released, from dotnet/Directory.Build.props. Fails if the VS Code
# extension's package.json says otherwise, or if a tag is given (v0.1.0) that names another.
set -euo pipefail

dotnet=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' dotnet/Directory.Build.props)
extension=$(node -p "require('./editors/vscode/package.json').version")

if [ "$dotnet" != "$extension" ]; then
  echo "::error::Directory.Build.props says $dotnet but editors/vscode/package.json says $extension." >&2
  exit 1
fi

if [ -n "${1:-}" ] && [ "${1#v}" != "$dotnet" ]; then
  echo "::error::The tag $1 doesn't match the version $dotnet in the repository." >&2
  exit 1
fi

echo "$dotnet"
