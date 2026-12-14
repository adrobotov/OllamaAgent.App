#!/usr/bin/env sh
set -eu

# Signs release files with the cosign private key from CI secrets and writes one bundle per file.
#
# Trust model: the repository carries only the public key (packaging/cosign.pub). The private key and
# its passphrase live in the secrets of every platform that publishes a release, so a compromised CI
# account cannot silently replace a release: the signature would not verify against the committed key.
#
# The switch is the public key itself. While packaging/cosign.pub is absent the project has no signing
# identity yet, so the release goes out unsigned with a visible warning. Once the public key is
# committed every release must be signed, because an unsigned artifact next to a signing key is worse
# than no signing at all: it looks verified and is not.
#
# Usage: sh tools/sign-artifacts.sh <file> [file...]
# Requires: COSIGN_PRIVATE_KEY (cosign encrypted private key) and COSIGN_PASSWORD (its passphrase).
# Optional: COSIGN_BIN when cosign is not on PATH.

public_key="packaging/cosign.pub"

if [ "$#" -eq 0 ]; then
    echo "Usage: sh tools/sign-artifacts.sh <file> [file...]" >&2
    exit 1
fi

if [ ! -f "${public_key}" ]; then
    echo "::warning::${public_key} is not committed, so the artifacts are published unsigned."
    echo "::warning::Run tools/generate-signing-key.ps1, commit the public key, add the secrets, and re-run."
    exit 0
fi

if [ -z "${COSIGN_PRIVATE_KEY:-}" ]; then
    echo "${public_key} is committed but COSIGN_PRIVATE_KEY is not set for this repository." >&2
    echo "Refusing to publish unsigned artifacts while a signing identity exists." >&2
    exit 1
fi

if [ -z "${COSIGN_PASSWORD+x}" ]; then
    echo "COSIGN_PASSWORD is not set; cosign would wait for a passphrase on a terminal that CI does not have." >&2
    exit 1
fi

# Resolve the cosign binary the same way verify-signature.ps1 does: COSIGN_BIN first, then PATH,
# then the locally installed pinned release in .cosign/. The installed file keeps the platform in its
# name (cosign-windows-amd64.exe), so the directory is globbed rather than a fixed name guessed.
if [ -n "${COSIGN_BIN:-}" ]; then
    cosign="${COSIGN_BIN}"
elif command -v cosign > /dev/null 2>&1; then
    cosign="cosign"
else
    cosign=""
    for candidate in .cosign/cosign .cosign/cosign.exe .cosign/cosign-*; do
        if [ -f "${candidate}" ]; then
            cosign="${candidate}"
            break
        fi
    done
    if [ -z "${cosign}" ]; then
        echo "cosign not found. Set COSIGN_BIN or run tools/install-cosign.sh first." >&2
        exit 1
    fi
fi

for file in "$@"; do
    if [ ! -f "${file}" ]; then
        echo "Cannot sign missing file: ${file}" >&2
        exit 1
    fi
    echo "Signing ${file}"
    "${cosign}" sign-blob --yes \
        --key "env://COSIGN_PRIVATE_KEY" \
        --bundle "${file}.sigstore.json" \
        "${file}"
done

echo "Signed $# file(s)."
