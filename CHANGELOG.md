# Changelog

Все заметные изменения проекта. Формат основан на Conventional Commits.
Релизные заметки на платформах генерируются из того же диапазона тегов
(`tools/generate-changelog.sh`), этот файл хранит историю целиком.

## v0.9.0 (2026-12-25)

### Возможности

- ollama: параметры генерации `temperature`, `top_p`, `num_ctx`, `num_predict`, `seed` и `keep_alive`
  в `/api/chat`; числовой `keep_alive` отправляется JSON-числом
- settings: схема настроек v3 с миграцией v2 → v3, валидацией и клампингом диапазонов
- ui: секция «Параметры генерации» в настройках — подсказки, ошибки валидации, сброс к дефолтам
- ollama: информация о модели (`/api/show`), загруженные модели (`/api/ps`), выгрузка модели
  (`keep_alive: 0`); в панели — контекст, квантование, возможности, VRAM и время до выгрузки
- multimodal: изображения (base64) для vision-моделей и вложения текстовых файлов с маркером
  `<attachment>` и лимитами на число и размер; сохраняются в документе диалога
- ui: прикрепление изображений и файлов, чипы вложений с удалением до отправки, отображение
  вложений в карточке сообщения
- agent: индикатор `prompt tokens / num_ctx` в статусе запуска и предупреждение при заполнении
  контекста на 85%; суммаризация отброшенной истории упоминает использованные инструменты

### Рефакторинг

- ollama: `OllamaClient` разделён на partial-файлы — транспорт и маппинг
- ui: `MainViewModel` разбит на partial-файлы, каждый файл укладывается в лимит 400 строк
- ui: пользовательские строки и статусы вынесены в словари `Strings.ru.axaml` / `Strings.en.axaml`
- tools: удалена legacy-обёртка `ToolArgumentParser.argument`

### Тесты

- покрытие `SdkMcpClientFactory` поднято до 95.4%
- 848 unit- и 8 acceptance-тестов; покрытие домена 89.46% при пороге 85%

## v0.8.1 (2026-12-14)

### Возможности

- mcp: ресурсы и промпты сервера как инструменты `list_resources`, `read_resource`, `list_prompts`,
  `get_prompt`; списки кэшируются на соединение
- mcp: OAuth 2.1 для удалённых серверов — блок `oauth` с `clientId`, `clientSecret`, `scopes`,
  `redirectUri`; возврат кода обслуживает loopback-слушатель, секреты подставляются через `${ENV}`
- skills: `allowed-tools` навыка ограничивает набор инструментов на текущий запуск и сбрасывается
  в начале следующего
- release: архивы подписываются cosign; публичный ключ в `packaging/cosign.pub`, рядом с каждым
  архивом публикуется `<архив>.sigstore.json`

### Безопасность

- mcp: содержимое ресурса и рендер промпта помечаются как недоверенные и обрезаются лимитом вывода
- mcp: блок `oauth` допустим только у удалённого сервера; ожидание входа ограничено двумя минутами
- release: подпись проверяется до распаковки архива; без ключа при наличии `packaging/cosign.pub`
  релиз падает, а не публикуется неподписанным

### Исправления

- ci: SourceCraft получает секреты подписи только через явное объявление `${{ secrets.* }}` в `env`
- ci: GitHub-джоба `publish` объявляет окружение `Standart`, иначе секреты окружения ей не видны
- ci: GitVerse отклоняет `.json` в ассетах релиза, поэтому бандл повторно загружается как `.txt`
- tests: loopback-тесты сведены в одну xUnit-коллекцию и повторяют пробу порта при коллизии

## v0.8.0 (2026-12-11)

### Возможности

- mcp: локальные серверы через stdio и удалённые через Streamable HTTP/SSE
- mcp: конфигурация `mcp.json` в формате `mcpServers`, глобальная и проектная, с приоритетом проекта
- mcp: инструменты серверов попадают в реестр под префиксом сервера и требуют подтверждения
- mcp: переподключение с экспоненциальным backoff, статусы и ошибки серверов в журнале
- skills: каталог навыков (Agent Skills) с frontmatter, приоритетом проектного каталога и валидацией
- skills: прогрессивное раскрытие — индекс в системном промпте и инструмент `skill` для чтения тела
- ui: секции «MCP-серверы» в настройках и «Навыки» в боковой панели, обе локализованы

### Безопасность

- mcp: дочерний процесс получает только кураторский набор переменных окружения, а не окружение агента
- mcp: удалённые серверы под флагом сети, https вне loopback, секреты только через `${ENV}`
- skills: чтение ресурсов ограничено каталогом навыка через `PathGuard`, вывод помечен как недоверенный

## v0.7.2 (2026-12-10)

### Исправления

- markdown output sanitizer dropped the newline between lines, so the whole answer reached the
  renderer as a single paragraph and headings, lists, code fences, tables and math blocks lost
  their structure

## v0.7.1 (2026-12-09)

### Исправления

- ui: dispose the window service provider on close
- ci: read the release token from RELEASE_API_KEY
- ci: rebuild gitverse release workflow against documented api and runner limits
- ci: gitlab release authenticates with JOB-TOKEN and updates an existing release instead of failing
- ci: sourcecraft publishes a draft release through the explicit publish endpoint
- ci: github release is created with draft and prerelease explicitly disabled

### Документация

- resync test counts, coverage and gitverse setup with HEAD

## v0.7.0 (2026-12-08)

### Возможности

- tools: wire SQLite FTS5 documentation index for project_docs_search
- security: add HTML sanitization for model responses
- ui: add Cancel button to settings window and close on save
- ui: delete projects and position list after deletion
- ui: remove per-code-block copy buttons from message frames
- security: add HTML sanitizer for model responses
- docs: add SQLite FTS5 index for project_docs_search

### Исправления

- ci: gitlab release uses standard dotnet image instead of release-cli
- ci: coverage gate bypass via COVERAGE_GATE_ALLOW_LOW for runners with low coverage
- ci: sourcecraft uses jq to escape changelog JSON; remove sbom artifact glob
- ci: smoke-test finds assembly in nested dirs; sbom handles CycloneDX 6.x CLI
- ci: smoke-test handles single-file publish; sourcecraft creates per-file checksums
- ci: simplify smoke-test-archive.ps1 for Linux pwsh compatibility
- orchestrator: preserve tool exchange boundaries in request window
- prevent async void from crashing on initialization and shutdown
- ui: avoid MethodAccessException in SettingsViewModel commands
- ui: remove deleted conversation from the visible list
- ui: position list on element above deleted conversation
- ui: add explicit dimensions to SettingsWindow DockPanel for designer preview
- ui: correct DockPanel child order so save button is visible
- ui: pin save button to bottom of settings window

### Рефакторинг

- introduce Microsoft.Extensions.DependencyInjection for composition root
- keep the 400-line file limit after adding LogIfFaulted
- extract the default model name into AgentSettings.DefaultModel
- observe fire-and-forget tasks with LogIfFaulted
- ui: convert ProjectWindow and DialogWindows to XAML with view models
- ui: convert SettingsWindow to standard MVVM with SettingsViewModel
- ui: rename SettingsWindow.cs to SettingsWindow.axaml.cs
- ui: move all static UI elements from SettingsWindow to XAML
- ui: move settings window layout to XAML
- ui: extract dialog composition from MainWindow into DialogWindows

### Тесты

- make acceptance suite deterministic and isolated
- acceptance: make the headless suite runnable and part of the solution
- make ProcessRunner batch-script test platform-neutral for Linux CI
- add ViewModelCoverageTests integration tests for UI ViewModels
- add DomainCoverageTests to cover exception paths in Domain classes
- add UncoveredLinesTests to raise coverage to 94.11%
- raise coverage from 78.47% to 93.33% with new test suites
- add DocumentationIndex and HtmlSanitizer tests to meet coverage gate
- acceptance: add Avalonia.Headless acceptance project

### Документация

- add comprehensive CI/CD setup guide for all platforms
- add GitFlic CI/CD setup guide
- sync roadmap — all Wave 3 items closed in Sprint 3
- document legacy argument wrapper and artifact signing policy
- add security policy, contributing guide and sync roadmap
- roadmap: sync the status block with the tree
- add coverage reporting tools and improvement summary
- ci: note where run history can be deleted per platform
- roadmap: update wave 2 status and document acceptance known issue
- roadmap: sync current structure with actual file sizes and add wave plans
- ci: record how GitVerse actually picks up workflow files

### Сборка и зависимости

- bump version to 0.7.0 to match the release tag
- update packages, clearing the transitive SQLite vulnerability

### CI/CD

- gitverse: add release workflow for GitVerse Tasks 2.0
- unified auto-changelog from conventional commits across all platforms
- add vulnerability scanning, SBOM generation and archive smoke testing
- gitflic: ...
- gitverse: build release artifacts from the tagged commit
- gitverse: add verify and publish workflows

## v0.6.1 (2026-12-04)

### Исправления

- ollama: apply saved server address without restart

### CI/CD

- gitlab: publish five platforms with changelog release notes

## v0.6.0 (2026-12-04)

### Возможности

- tools: add IToolPlugin extension API
- session: restore active project, conversation and scroll offset
- settings: add SchemaVersion and forward migrations
- domain: sanitize conversation names via ConversationNaming

### Исправления

- assets: repair malformed appicon.ico header
- ui: isolate agent runs and cancel them on window close
- ollama: stop retrying a stream once content was emitted

### Рефакторинг

- ui: bind MainWindow to the view model
- ui: add view models and IUiInteraction for the binding redesign

### Документация

- roadmap: record the appicon fix in stage B

### CI/CD

- make sourcecraft publish script sh-compatible

### Прочее

- release: bump to 0.6.0 and document stage D
- release: bump to 0.5.4 and document stage C
- release: bump to 0.5.3 and document stage B

## v0.5.2 (2026-12-04)

### Исправления

- harden stores and analyzer (v0.5.2)

### CI/CD

- publish SourceCraft release with build artifacts on v* tags

## v0.5.1 (2026-12-03)

### Тесты

- split AgentTests.cs into zone files with shared test doubles

### Документация

- record SourceCraft CI/CD status and cube-settings gotcha

### CI/CD

- fix SourceCraft config parsing by dropping cube-level settings
- add SourceCraft pipeline with verify and release workflows

### Прочее

- release v0.5.1

## v0.5.0 (2026-12-03)

### Исправления

- network: bound Ollama request timeouts and error body reads
- streaming: cap pending buffer size instead of chunk count

### Рефакторинг

- agents: move build/command/project-test into BuildTools
- agents: move approval decisions into ToolApprovalRules
- agents: extract process runner and executable locator
- agents: extract ToolOutputLimiter from AgentTools
- agents: move filesystem tools out of AgentTools
- agents: move project scanning out of AgentTools
- agents: split shell parsing, path guard and policy out of AgentTools
- agents: move git classification into GitCommandPolicy
- ui: move conversation state into ConversationViewModel
- agent: share one tool step lifecycle between run and retry
- organize app code into Domain and UI layers

### Тесты

- agents: cover BuildTools and IdleTimeoutStream branches to 100%
- agents: cover all approval-rule branches and pin the git output asymmetry
- agents: cover both shell-quoting dialects of the argument parser
- cover streaming regressions and embedded window icon

### Документация

- update ROADMAP with stage 3.3 completion
- record stage 3 progress and plan for next working day
- add next-day plan to roadmap (stage 3.1a start)
- mark roadmap stage 1 done and record the real timeout design
- rewrite roadmap with current state and structured backlog

### CI/CD

- gate coverage on the domain at 85% with the Avalonia layer excluded

### Прочее

- release v0.5.0

## v0.4.1 (2026-12-02)

### Исправления

- harden git and tool execution (v0.4.1)

### Прочее

- ignore .vscode directory

## v0.4.0 (2026-12-02)

### Возможности

- phase 3 architecture and quality gates

### Прочее

- release v0.4.0
- Make workflow journal interactive
- Show workflow journal in UI
- Add approval gated project tests
- Analyze project metadata safely
- Add bounded project documentation search
- Add read-only project analyzer
- Add Git operation previews
- Protect Git write operations
- Make tool security safe by default
- Fix Ctrl+Enter prompt submission

## v0.3.0 (2026-11-28)

### Прочее

- Release v0.3.0
- Avoid duplicate cancelled events
- Add workflow step cancellation and journal
- Add release links to README
- Resolve filesystem symlinks against allowed directories

## v0.2.2 (2026-11-28)

### Прочее

- Attach platform packages to releases

## v0.2.1 (2026-11-28)

### Прочее

- Restore publish runtime implicitly per RID
- Fix runtime restore for GitLab releases

## v0.2.0 (2026-11-28)

### Прочее

- Allow validated commands through Linux shell
- Fix GitLab CI pipeline validation
- Add GitLab CI/CD pipeline
- Add dedicated file read and write tools
- Add PATH toolchain and build tools
- Allow unrestricted tool execution
- Add filesystem write tools
- Fix readonly markdown scrollbar style
- Fix readonly markdown wrapping style
- Normalize structured tool arguments
- Describe platform command constraints
- Resolve filesystem paths from project root
- Add tool retry action
- Add plan approval mode
- Show tool approval status
- Add tool execution status cards
- Add message editing and regeneration
- Improve markdown code block rendering
- Add code block copy buttons
- Show agent run status and duration
- Retry transient Ollama requests
- Separate Ollama transport and streaming parser
- Harden tool network and argument policies
- Stabilize project and settings persistence
- Add project selection and align model refresh
- Add refresh buttons for model lists
- Avoid blocking conversation saves
- Avoid blocking project initialization
- Add project-scoped conversations
- Use full dialog names when renaming
- Restore configured model selection
- Localize and improve settings selectors
- Ignore localpilot workspace files
- Use compact icons for conversation actions
- Fix synchronous conversation save deadlock
- Prevent startup conversation load deadlock
- Improve conversation list metadata
- Import saved conversations
- Manage saved conversations
- Add saved conversation selection
- Persist conversations and show tool activity
- Add stop control for active agent runs
- Add editable application settings
- Harden web search tool
- Validate settings and limit chat history
- Connect agent settings and run states
- Harden Ollama protocol error handling
- Centralize tool definitions and handlers
- Add tool approval decision modes
- Run allowed commands without a shell
- Enforce safer tool defaults and add approval dialog
- Add tool policy and agent settings

## v0.1.0 (2026-11-24)

### Прочее

- Update actions for Node.js 24
- Add build test and release workflows
- Add MIT license
- Harden agent tool execution
- Initial project state
