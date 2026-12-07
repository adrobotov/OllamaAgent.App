# Security Policy

## Supported Versions

| Version | Supported          |
|---------|--------------------|
| 0.6.x   | :white_check_mark: |

## Reporting a Vulnerability

If you discover a security vulnerability, please report it by emailing the maintainers. 

**Please do not open a public GitHub issue for security vulnerabilities.**

When reporting, please include:
- Type of issue
- Steps to reproduce
- Potential impact
- Any possible mitigation

You should receive a response within 48 hours.

## Security Model

Ollama Agent runs with the privileges of the current user. The tool policy provides defense-in-depth but is not a sandbox:

- File system access is restricted to allowed directories
- Command execution requires explicit approval for dangerous operations
- Git operations are filtered through an allowlist
- Network access is disabled by default

## Dependency Scanning

CI runs `dotnet list package --vulnerable --include-transitive` on every push and pull request. Known vulnerabilities will fail the build.

## SBOM

Releases include a CycloneDX SBOM in JSON format describing the component graph.
