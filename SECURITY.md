# Security Policy

## Supported Versions

| Version | Supported          |
|---------|--------------------|
| 0.8.x   | :white_check_mark: |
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

## MCP servers (v0.8.0)

An MCP server is code the agent runs or talks to, so it is treated as an untrusted component:

- **Child processes.** A stdio server is started with the curated environment (`PATH`, `HOME`, `PATHEXT` on
  Windows) plus the variables listed in its `env` entry. `InheritEnvironmentVariables` is false, so the agent's
  own environment — including anything holding a token — is never handed to the server.
- **Secrets.** `env` and `headers` values may reference `${VAR}` or `${VAR:-default}`. Resolved values are used
  only for the connection and are never written to the NDJSON log; tool arguments and tool output are not logged
  either.
- **Remote endpoints.** A remote server connects only when the tool policy allows both network access and remote
  MCP, and the URL is `https`. Plain `http` is accepted for `localhost`, `127.0.0.1` and `::1` only.
- **Approval.** Every tool of a server is external (`server__tool`), so the first call asks for confirmation.
  "Always allow" is scoped to the server, because its tool list can change between runs.
- **Content.** Tool results are labelled as untrusted and truncated to the output limit, so a chatty or hostile
  server cannot push the conversation out of the context window or inject instructions that outrank the user.
- **Configuration.** A corrupt `mcp.json` is moved aside rather than trusted; an entry that cannot be connected to
  is dropped on write.

## Skills (v0.8.0)

A skill is a document the model reads, so it is treated as content, not as a higher-priority instruction:

- **Path containment.** A resource read is resolved through `PathGuard` against the skill's own directory, with
  reparse points resolved before the comparison; anything outside is refused. One resource is at most 512 KB.
- **Naming.** A skill name must match `[a-z0-9]+(-[a-z0-9]+)*` and be at most 64 characters, so a skill cannot
  impersonate a built-in tool.
- **Prompt budget.** Only the index (name and description, at most 40 entries) is sent with every request; the
  body arrives through the skill tool when the model asks for it.
- **Trust.** Skill bodies and resources are returned with an untrusted-content marker, and the skill tool itself
  goes through the approval dialog like any other external tool.

## Dependency Scanning

CI runs `dotnet list package --vulnerable --include-transitive` on every push and pull request. Known vulnerabilities will fail the build.

## SBOM

Releases include a CycloneDX SBOM in JSON format describing the component graph.
