#!/usr/bin/env sh
set -eu

# Fails when NuGet reports known vulnerable packages for the solution.
# Usage: sh tools/security-audit.sh [solution]
solution="${1:-OllamaAgent.slnx}"

echo "Running dependency vulnerability scan..."
dotnet list "${solution}" package --vulnerable --include-transitive
