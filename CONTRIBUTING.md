# Contributing to Ollama Agent

Thank you for your interest in contributing!

## Getting Started

1. Fork the repository
2. Clone your fork: `git clone https://github.com/YOUR_USERNAME/AiElectron.git`
3. Create a branch: `git checkout -b feature/my-feature`
4. Make your changes
5. Run the test suite: `dotnet test OllamaAgent.slnx`
6. Run format check: `dotnet format OllamaAgent.slnx --verify-no-changes`
7. Commit your changes using conventional commits
8. Push to your fork and create a Pull Request

## Development Setup

- .NET 10 SDK
- An Ollama instance running locally (optional, for manual testing)

## Code Style

- Follow the existing code style
- Run `dotnet format` before committing
- All public APIs must have XML documentation
- Treat warnings as errors (enabled in `Directory.Build.props`)

## Testing

- Unit tests live in `tests/OllamaAgent.Tests`
- Acceptance tests live in `tests/OllamaAgent.Acceptance`
- All tests must pass before merging
- Coverage gate is enforced at 85% for domain code

## Commit Messages

Use conventional commits format:
- `feat:` new feature
- `fix:` bug fix
- `docs:` documentation changes
- `test:` adding tests
- `refactor:` code refactoring
- `ci:` CI/CD changes
- `chore:` maintenance tasks

## Pull Request Process

1. Update documentation if needed
2. Add tests for new functionality
3. Ensure all CI checks pass
4. Request review from maintainers

## Questions?

Open a discussion or issue for questions about contributing.
