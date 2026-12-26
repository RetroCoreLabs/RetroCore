#!/usr/bin/env bash
set -euo pipefail

PROJECT="RetroCore.Cli/RetroCore.Cli.csproj"

dotnet build "$PROJECT" && dotnet run --project "$PROJECT" --no-build
