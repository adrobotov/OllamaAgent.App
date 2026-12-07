#!/usr/bin/env sh
set -eu

# Generates a changelog from conventional commits between two git refs.
# Usage: sh tools/generate-changelog.sh [from-ref] [to-ref]
# If refs are omitted, uses the latest tag and HEAD.

from="${1:-}"
to="${2:-HEAD}"

if [ -z "$from" ]; then
    from=$(git describe --tags --abbrev=0 --match 'v*' "${to}^" 2>/dev/null || git rev-list --max-parents=0 HEAD)
fi

range="${from}..${to}"
if ! git rev-parse "${from}" >/dev/null 2>&1; then
    range="$to"
fi

{
    echo "## Changes"
    echo ""
    git log --no-merges --pretty=format:'- %s (%h)' $range
    echo ""
} 
