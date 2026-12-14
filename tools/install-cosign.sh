#!/usr/bin/env sh
set -eu

# Installs a pinned cosign release into a local directory and verifies its checksum.
#
# The release pipelines sign every archive with a private key held in CI secrets, so the tool has to
# be pinned: an unpinned download would let a compromised or simply newer cosign change what "signed"
# means between two releases of the agent. The checksums below are the ones published next to v3.1.6.
#
# Usage: sh tools/install-cosign.sh [target-directory]
# Prints the path of the binary to stdout (last line), diagnostics go to stderr.

version="3.1.6"
target_dir="${1:-.cosign}"

case "$(uname -s)" in
    Linux) os="linux" ;;
    Darwin) os="darwin" ;;
    MINGW* | MSYS* | CYGWIN*) os="windows" ;;
    *) echo "Unsupported OS: $(uname -s)" >&2; exit 1 ;;
esac

case "$(uname -m)" in
    x86_64 | amd64) arch="amd64" ;;
    arm64 | aarch64) arch="arm64" ;;
    *) echo "Unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac

asset="cosign-${os}-${arch}"
if [ "${os}" = "windows" ]; then asset="${asset}.exe"; fi

# Checksums published in cosign_checksums.txt for the pinned release.
case "${asset}" in
    cosign-linux-amd64) expected="318a99ade4156a0c4113aa983b46c0a0830fa7896a096c63121ee47b610a94c6" ;;
    cosign-linux-arm64) expected="bbb2ebc765f483cf9fac42da8763dddc2b55b350ee12ea0c44a520a6d6d52334" ;;
    cosign-darwin-amd64) expected="a91eebd5824c1d40a2f3fb730a65f470ec0acf99e5c63dc7b79c322eeb9b5549" ;;
    cosign-darwin-arm64) expected="0ce6045c42e9f21427b3a8b70d54b130ca35cdd88a38358cc303fc6fec7366ba" ;;
    cosign-windows-amd64.exe) expected="0a5abb35f16b18266d6f3991cb69f8933c4449c1eafb475ae57bde554b273ddf" ;;
    *) echo "No pinned checksum for ${asset}" >&2; exit 1 ;;
esac

mkdir -p "${target_dir}"
url="https://github.com/sigstore/cosign/releases/download/v${version}/${asset}"
echo "Downloading ${asset} v${version}" >&2
curl --fail --silent --show-error --location --output "${target_dir}/${asset}" "${url}"

if command -v sha256sum > /dev/null 2>&1; then
    actual=$(sha256sum "${target_dir}/${asset}" | cut -d' ' -f1)
elif command -v shasum > /dev/null 2>&1; then
    actual=$(shasum -a 256 "${target_dir}/${asset}" | cut -d' ' -f1)
else
    echo "Neither sha256sum nor shasum is available to verify the download" >&2
    exit 1
fi

if [ "${actual}" != "${expected}" ]; then
    echo "Checksum mismatch for ${asset}: expected ${expected}, got ${actual}" >&2
    rm -f "${target_dir}/${asset}"
    exit 1
fi

chmod +x "${target_dir}/${asset}"
echo "${target_dir}/${asset}"
