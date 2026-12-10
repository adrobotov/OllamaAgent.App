#!/usr/bin/env sh
set -eu

# Builds a Debian package out of a self-contained linux publish folder.
#
# Usage: sh packaging/linux/build-deb.sh <publish-dir> <version> <output-dir>
#
# The application is installed under /opt and reached through /usr/bin/ollama-agent, so nothing is
# written outside those two paths and the package uninstalls cleanly.

publish_dir="${1:?usage: build-deb.sh <publish-dir> <version> <output-dir>}"
version="${2:?usage: build-deb.sh <publish-dir> <version> <output-dir>}"
output_dir="${3:?usage: build-deb.sh <publish-dir> <version> <output-dir>}"

if [ ! -f "${publish_dir}/OllamaAgent.App" ]; then
    echo "OllamaAgent.App was not found in ${publish_dir}; publish the linux-x64 build first" >&2
    exit 1
fi

case "$(uname -m)" in
    x86_64) architecture="amd64" ;;
    aarch64) architecture="arm64" ;;
    *) echo "Unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac

staging=$(mktemp -d)
trap 'rm -rf "${staging}"' EXIT

root="${staging}/pkg"
mkdir -p \
    "${root}/DEBIAN" \
    "${root}/opt/ollama-agent" \
    "${root}/usr/bin" \
    "${root}/usr/share/applications" \
    "${root}/usr/share/icons/hicolor/256x256/apps"

cp -r "${publish_dir}/." "${root}/opt/ollama-agent/"
chmod 755 "${root}/opt/ollama-agent/OllamaAgent.App"
ln -s /opt/ollama-agent/OllamaAgent.App "${root}/usr/bin/ollama-agent"

# The desktop entry and the icon ship with the package; the .desktop file is the launcher that
# menu systems read, so Exec has to point at the symlink rather than the /opt path.
cp "$(dirname "$0")/ollama-agent.desktop" "${root}/usr/share/applications/ollama-agent.desktop"
# One icon for every target: the same PNG the Windows package and the app window use.
cp "$(dirname "$0")/../../src/OllamaAgent.App/Assets/appicon.png" \
    "${root}/usr/share/icons/hicolor/256x256/apps/ollama-agent.png"

size=$(du -sk "${root}/opt" | cut -f1)

cat > "${root}/DEBIAN/control" <<EOF
Package: ollama-agent
Version: ${version}
Section: utils
Priority: optional
Architecture: ${architecture}
Maintainer: adrobotov <adrobotov@users.noreply.github.com>
Depends: libx11-6, libice6, libsm6, libfontconfig1, libfreetype6
Installed-Size: ${size}
Description: Local AI agent for Ollama models
 Desktop agent for a locally running Ollama server: chat with streaming responses,
 a tool policy with per-operation approval, projects with a documentation index.
EOF

mkdir -p "${output_dir}"
output="${output_dir}/ollama-agent_${version}_${architecture}.deb"
dpkg-deb --build --root-owner-group "${root}" "${output}"

echo "built ${output} ($(du -h "${output}" | cut -f1))"
dpkg-deb --info "${output}" | sed -n '1,20p'
