# Artifact Signing Policy

## Current State (v0.7.2)

- All release archives are accompanied by SHA-256 checksums: a `.sha256` file next to each
  archive on GitHub, GitLab, hub.mos.ru and SourceCraft, and a single `SHA256SUMS.txt` on
  GitVerse (the platform rejects `.sha256` as a release asset).
- GitFlic publishes no release yet: its pipelines stay `PENDING` until a CI/CD agent is
  attached to the project, so the checksums above do not exist there.
- CI smoke tests verify checksum integrity before publishing.
- SBOM (CycloneDX JSON) is generated and attached to releases on GitHub.
- `CHANGELOG.md` in the repository mirrors the conventional-commit notes that every
  platform generates for a release.

## Future: Artifact Signing

Full artifact signing requires infrastructure decisions:

### Options

1. **Sigstore/cosign** — keyless signing via OIDC, works with GitHub Actions and GitLab CI.
   - Pros: no key management, transparent, works cross-platform.
   - Cons: requires Fulcio/Rekor infrastructure, may not work on all git forges.

2. **Authenticode** — Windows code signing certificate.
   - Pros: native Windows trust, SmartScreen reputation.
   - Cons: requires purchased certificate, macOS/Linux don't use it.

3. **Apple notarization** — required for macOS distribution outside App Store.
   - Pros: required by Apple for Gatekeeper.
   - Cons: requires Apple Developer account.

### Decision

Artifact signing is **deferred** until the project has:

- A clear distribution channel strategy (which platforms are primary).
- Budget for certificates if needed.
- Consensus on the signing infrastructure across all git forges.

### Interim mitigation

- SHA-256 checksums are published with every release.
- Users can verify integrity with `sha256sum -c SHA256SUMS.txt` (GitVerse) or
  `sha256sum -c <archive>.sha256` (other platforms).
- SBOM provides component transparency.
- Archives are built from the tagged commit by dedicated CI jobs, not on a developer
  machine, so the published bytes are reproducible from the tag.
