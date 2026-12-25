# Artifact Signing Policy

## Current State

- All release archives are accompanied by SHA-256 checksums: a `.sha256` file next to each
  archive on GitHub, GitLab, hub.mos.ru and SourceCraft, and a single `SHA256SUMS.txt` on
  GitVerse (the platform rejects `.sha256` as a release asset).
- Archives are signed with cosign: every release carries a `<archive>.sigstore.json` bundle next
  to the archive. Verification uses the public key committed at `packaging/cosign.pub`.
- The Windows MSIX and the Debian package (built by `.github/workflows/packaging.yml`) are
  published **unsigned**: the MSIX installs with `Add-AppxPackage -AllowUnsigned` or on a machine
  with developer mode, and the `.deb` carries no maintainer signature. Both need a certificate
  that the project does not have. Authenticode and Apple notarization are not planned because
  there is no budget for paid certificates; cosign, SHA-256 and SBOM remain the trust chain.
- CI smoke tests verify the checksum and the signature before publishing.
- SBOM (CycloneDX JSON) is generated and attached to releases on GitHub.
- `CHANGELOG.md` in the repository mirrors the conventional-commit notes that every
  platform generates for a release.

## Decision: cosign with a private key

The project signs with `cosign sign-blob` using a private key held in the secrets of every
publishing platform. Alternatives were rejected:

| Option | Why rejected |
|---|---|
| Sigstore/cosign keyless (OIDC) | The signature is bound to one forge's OIDC issuer. The project publishes to six platforms that are all first-class, so a keyless signature would have to be rebuilt whenever the primary channel moves. |
| Authenticode certificate | Requires a purchased certificate; covers Windows only. Not planned: the project has no budget for paid certificates. |
| Apple notarization | Requires an Apple Developer account; covers macOS only. Not planned: the project has no budget for paid certificates. |
| No signing | Leaves authenticity unverifiable and forces MSIX users to bypass a protection. |

A private key costs nothing, works on every platform and verifies offline against the committed
public key. The price is key custody: the private key must be backed up, and losing it means
re-issuing the signing identity.

## Setting Up the Signing Identity

The identity is created once, on a maintainer machine, and never by CI:

```powershell
pwsh -NoProfile -File tools/generate-signing-key.ps1
```

The script refuses to write the private key inside the repository, prompts for a passphrase,
round-trips the pair (sign, then verify) and prints the next steps. After it succeeds:

1. Commit the public key: `git add packaging/cosign.pub`.
2. Add `COSIGN_PRIVATE_KEY` with the contents of the private key file to every publishing
   platform.
3. Add `COSIGN_PASSWORD` with the passphrase.
4. Back up the private key somewhere outside the repository and outside CI.

The public key is the switch. While `packaging/cosign.pub` is absent the pipelines publish
unsigned and print a visible warning, because the project has no signing identity yet. Once it
is committed, `tools/sign-artifacts.sh` fails the release when the secrets are missing: an
unsigned artifact next to a signing identity looks verified and is not.

## Verifying a Release

```powershell
cosign verify-blob `
  --key packaging/cosign.pub `
  --bundle OllamaAgent-win-x64.zip.sigstore.json `
  OllamaAgent-win-x64.zip
```

`cosign verify-blob` prints `Verified OK` and exits 0 when the archive was produced by the holder
of the private key and its bytes have not changed. Without cosign the checksum still proves
integrity: `sha256sum -c <archive>.sha256`.

The same check runs in CI through `tools/verify-signature.ps1`, which is what
`tools/smoke-test-archive.ps1` calls before an archive is unpacked.

### GitVerse asset names

GitVerse accepts only a whitelist of release-asset extensions and rejects both `.sha256` and
`.json`, while `.txt` goes through. The pipeline therefore uploads each bundle under its own name
first and retries as `<archive>.sigstore.json.txt` when the platform refuses the `.json` name. On
this channel the bundle arrives with the extra `.txt` suffix: rename it back to
`<archive>.sigstore.json` before running `cosign verify-blob`. The content is the same bundle.

## Key Custody

- The private key lives outside the repository; `.gitignore` refuses `cosign.key` and
  `*.sigstore.json` so a local run cannot commit them.
- `tools/install-cosign.sh` pins cosign to a release and verifies its SHA-256, so a newer cosign
  cannot silently change what "signed" means between two agent releases.
- Rotation: generate a new key pair, publish the new `packaging/cosign.pub`, and verify older
  releases against the older key. Until then, treat the current key as the only trusted one.
