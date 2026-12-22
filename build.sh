#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
source tools/env.sh
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
packaging/publish.sh "${1:-osx-arm64}"
