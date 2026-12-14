# План развития: MCP (локальные и удалённые) и навыки (Agent Skills)

**Проект:** Ollama Agent — desktop-агент на C#/.NET 10 + Avalonia для локальных моделей Ollama.
**Исходная версия:** v0.7.2, HEAD `eea2212`; 601 unit + 7 acceptance-тестов, coverage-gate 85% по домену.
**Цель:** добавить поддержку локальных (stdio) и удалённых (Streamable HTTP/SSE) MCP-серверов, а также «навыков» по спецификации Agent Skills (agentskills.io).

## Фактическое состояние (проверено)

| Проверка | Факт |
|---|---|
| API расширений | `Domain/IToolPlugin.cs`: `Name`, `Definitions`, `ExecuteAsync(toolName, argument, ct)` |
| Реестр инструментов | `Domain/AgentTools.cs` (390 строк): 26 встроенных + плагины, `Names`, `GetDefinitions(enabled)`, `ExecuteAsync` с политикой (disabled / network / approval) |
| Схемы | `ToolParameters`/`ToolProperty` в `AgentOrchestrator.cs` — только `type` + `description`, без вложенности и enum |
| Плагины | подаются только через конструктор `AgentTools`; динамической регистрации нет |
| `ToolPolicy.EnabledTools` | статический список имён, MCP-инструменты в него не попадут |
| Системный промпт | отсутствует; `MessageRole.System` используется только для суммаризации истории |
| Композиция | `Application/AgentRuntimeFactory.cs` создаёт `HttpClient` → `OllamaClient` → `AgentTools` → `AgentOrchestrator` на каждый проект |
| DI | `Application/ServiceCollectionExtensions.cs` (`AddAgentServices`) |
| Настройки | `Domain/AgentSettings.cs`, `SchemaVersion = 2`, миграции при чтении |
| Пути | `Domain/AppPaths.cs`, override `OLLAMA_AGENT_APPDATA` |
| Безопасность | `Domain/PathGuard.cs`, `ToolApprovalRules.cs`, `ToolOutputLimiter.cs`, `HtmlSanitizer.cs`; NDJSON-лог не пишет аргументы и вывод инструментов |
| Гейты | `dotnet format --verify-no-changes`, `git diff --check`, Release build 0/0, `dotnet test`, coverage ≥ 85% по домену; файл ≤ 400 строк; комментарии в коде — английские, документация — русская |

## Техническая база (первоисточники)

**MCP C# SDK:** NuGet `ModelContextProtocol` 2.4.1 (поддерживает `net10.0`).
- `McpClient.CreateAsync(transport)`, `McpClient.ResumeSessionAsync(transport, ResumeClientSessionOptions)`.
- `ListToolsAsync()` → `IList<McpClientTool>`; `McpClientTool : AIFunction`; `CallToolAsync(name, Dictionary<string, object?>, ct)` → `CallToolResult { Content, IsError, StructuredContent }`; блоки `TextContentBlock`, `ImageContentBlock`, `AudioContentBlock`, `EmbeddedResourceBlock`.
- `StdioClientTransport` + `StdioClientTransportOptions { Command, Arguments, WorkingDirectory, EnvironmentVariables, InheritEnvironmentVariables, ShutdownTimeout, StandardErrorLines, Name }`, `StdioClientTransportOptions.GetDefaultEnvironmentVariables()`.
- `HttpClientTransport` + `HttpClientTransportOptions { Endpoint, TransportMode, ConnectionTimeout, AdditionalHeaders, KnownSessionId }`; `HttpTransportMode.AutoDetect | StreamableHttp | Sse`.
- OAuth 2.1 / PKCE: пространство имён `ModelContextProtocol.Authentication` (`ClientOAuthProvider`, `ClientOAuthOptions`).
- Конфиг: портативный формат `mcpServers` (`command`/`args`/`env`/`cwd`; `type`/`url`/`headers`/`tools`).

**Agent Skills:** https://agentskills.io/specification
- Каталог навыка + `SKILL.md` = YAML frontmatter + Markdown.
- Обязательны `name` (≤64, `a-z0-9-`, без ведущих/хвостовых и двойных дефисов, совпадает с именем каталога) и `description` (1–1024).
- Опциональны `license`, `compatibility` (≤500), `metadata` (map string→string), `allowed-tools`.
- Progressive disclosure: метаданные (~100 токенов) → тело `SKILL.md` (<5000 токенов) → ресурсы (`scripts/`, `references/`, `assets/`).

## Глобальные ограничения

- `TreatWarningsAsErrors=true`, `AnalysisLevel=latest` — новый код собирается с 0 предупреждений.
- Файл — не больше 400 строк.
- `Domain/` не зависит от DI и Avalonia; новые типы — там, где живёт их логика.
- CI офлайн: тесты MCP не поднимают реальные `npx`/HTTP-серверы — нужен шов `IMcpClientFactory`.
- Новые возможности не обходят `ToolPolicy`, approval и `PathGuard`.
- Аргументы и вывод инструментов не попадают в NDJSON-лог.

---

## Волна 0. Фундамент реестра инструментов (поведение не меняется)

1. [x] **Динамический реестр плагинов в AgentTools**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - src/OllamaAgent.App/Domain/AgentTools.cs
        - src/OllamaAgent.App/Domain/IToolPlugin.cs
        - tests/OllamaAgent.Tests/AgentToolsRegistryTests.cs
        - tests/OllamaAgent.Tests/ToolPluginTests.cs
        - tests/OllamaAgent.Tests/ToolSchemaTests.cs (новый)
    - Добавить `AddPlugins`/`RemovePlugin` и событие `ToolsChanged`; расширить `ToolParameters`/`ToolProperty`
      через `[JsonExtensionData]` под произвольные ключи JSON-схемы (вложенность, enum, `additionalProperties`),
      сохранив текущие 26 встроенных схем.
    - Готово: `AddPlugins` возвращает добавленные имена и заменяет инструменты того же плагина (переподключение);
      `RemovePlugin` снимает все инструменты владельца; `GetDefinitions` читает реестр под одной блокировкой;
      `PluginTool` хранит `Owner`; тесты `ToolSchemaTests` фиксируют round-trip вложенной схемы.

2. [x] **Нейминг и политика внешних инструментов**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - src/OllamaAgent.App/Domain/McpToolNaming.cs (новый)
        - src/OllamaAgent.App/Domain/ToolPolicy.cs
        - src/OllamaAgent.App/Domain/ToolApprovalRules.cs
        - src/OllamaAgent.App/Domain/Constants.cs
        - tests/OllamaAgent.Tests/McpToolNamingTests.cs (новый)
    - Имя вида `<server>__<tool>` с санитизацией и лимитом 64 символа; `ToolPolicy.RequireApprovalForMcp`
      (по умолчанию true), `AllowRemoteMcp`, `McpToolTimeoutSeconds`; approval по умолчанию для внешних
      инструментов, «always allow» — на уровне сервера (`mcp <server>`); `EnabledTools` больше не блокирует
      динамические имена (их гейт — конфигурация сервера + выбор запуска).

3. [x] **Слой системного промпта**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - src/OllamaAgent.App/Domain/ISystemPromptBuilder.cs (новый)
        - src/OllamaAgent.App/AgentOrchestrator.cs
        - tests/OllamaAgent.Tests/AgentOrchestratorTests.cs
    - `ISystemPromptBuilder.Build()` внедрён в `BuildRequestWindow`: системное сообщение добавляется к каждому
      запросу перед сводкой истории и не попадает в сохраняемый диалог. Реализация появится в задаче 12.

**Гейты волны 0:** `dotnet format --verify-no-changes` ✅, Release build 0/0 ✅, 645 unit ✅, 7 acceptance ✅.

## Волна 1. MCP: локальные (stdio) серверы

4. [x] **Конфигурация MCP**
    - Навыки: koda-coder, writing-tests, research
    - Файлы:
        - src/OllamaAgent.App/OllamaAgent.App.csproj (ModelContextProtocol 2.4.1)
        - src/OllamaAgent.App/Domain/Mcp/McpServerConfig.cs (новый)
        - src/OllamaAgent.App/Domain/Mcp/McpConfigStore.cs (новый)
        - src/OllamaAgent.App/Domain/AppPaths.cs
        - tests/OllamaAgent.Tests/McpConfigStoreTests.cs (новый)
    - Формат `mcpServers`; глобальный `%APPDATA%/OllamaAgent/mcp.json` и проектный `<project>/.ollama-agent/mcp.json` (проект важнее); развёртывание `${ENV}` в env/headers; карантин повреждённого файла по образцу `ProjectStore`; пути в `AppPaths` с поддержкой `OLLAMA_AGENT_APPDATA`.

5. [x] **McpServerHost: подключение, кеш, вызовы, жизненный цикл**
    - Навыки: koda-coder, writing-tests, research
    - Файлы:
        - src/OllamaAgent.App/Infrastructure/Mcp/McpServerHost.cs (новый)
        - src/OllamaAgent.App/Infrastructure/Mcp/IMcpClientFactory.cs (новый, шов для тестов)
        - src/OllamaAgent.App/Application/ServiceCollectionExtensions.cs
        - tests/OllamaAgent.Tests/McpServerHostTests.cs (новый)
    - Singleton + `IAsyncDisposable` вне пер-проектного рантайма: `McpClient.CreateAsync` над `StdioClientTransport`, `ListToolsAsync` с кешированием, `CallToolAsync`, переподключение и backoff, `ShutdownTimeout`, stderr в `IAppLogger`.
    - Безопасность: `InheritEnvironmentVariables = false` + `GetDefaultEnvironmentVariables()`; первый запуск команды — approval, затем доверие в конфиге.

6. [x] **Мост McpToolPlugin в реестр инструментов**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - src/OllamaAgent.App/Domain/Mcp/McpToolPlugin.cs (новый)
        - src/OllamaAgent.App/Application/AgentRuntimeFactory.cs
        - src/OllamaAgent.App/UI/ViewModels/MainViewModel.cs
    - `IToolPlugin` на сервер: схемы из `Tool.InputSchema`, `TextContentBlock` → текст, `IsError` → `ToolResult(false)`, image/audio → текстовая заглушка; вывод через `ToolOutputLimiter` и обёртку «untrusted external content»; подписка на событие смены имён, чтобы список инструментов в UI обновлялся без пересоздания рантайма.

7. [x] **UI управления MCP-серверами**
    - Навыки: koda-coder
    - Файлы:
        - src/OllamaAgent.App/UI/ViewModels/McpSettingsViewModel.cs (новый)
        - src/OllamaAgent.App/UI/SettingsWindow.axaml(.cs)
        - src/OllamaAgent.App/Application/IUiInteraction.cs
        - src/OllamaAgent.App/UI/MainWindow.axaml.cs
        - src/OllamaAgent.App/UI/Resources/Strings.ru.axaml, Strings.en.axaml
    - Секция «MCP-серверы»: список, вкл/выкл, добавить/изменить/удалить, статус подключения, число инструментов, ошибки; ключи строк в обоих словарях (тест `UiStringsTests` сверяет наборы).
    - Готово: `McpServerOptionViewModel` (транспорт, команда/url, вкл) + коллекция `McpServers` в `SettingsViewModel`
      с валидацией каждой строки; `SettingsWindow.axaml` рендерит секцию, строки берут ключи из словарей;
      `IUiInteraction.ShowSettingsAsync` получает список серверов и колбэк сохранения, `MainViewModel`
      перечитывает конфигурацию и переподключается после сохранения.

## Волна 2. MCP: удалённые серверы и безопасность

8. [x] **HTTP/SSE транспорт**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - src/OllamaAgent.App/Infrastructure/Mcp/McpServerHost.cs
        - src/OllamaAgent.App/Domain/Mcp/McpServerConfig.cs
        - tests/OllamaAgent.Tests/McpRemoteTransportTests.cs (новый)
    - `HttpClientTransport` с `HttpTransportMode.AutoDetect`, `Endpoint`, `AdditionalHeaders`, `ConnectionTimeout`; маппинг ошибок транспорта в состояния сервера; опциональное возобновление сессии через `KnownSessionId`/`ResumeSessionAsync`.
    - Готово: `SdkMcpClientFactory.BuildHttpOptions`/`BuildStdioOptions` вынесены в чистые методы и покрыты
      `McpRemoteTransportTests` (AutoDetect, явный транспорт, разворачивание `${ENV}` в url и заголовках,
      пол таймаута, отсутствие наследования окружения процесса); ошибки транспорта приходят в `McpServerState.Failed`
      с причиной, повторная попытка — по экспоненциальному backoff. Возобновление сессии (`KnownSessionId`)
      отложено: SDK не отдаёт session id клиенту, а переподключение уже переоткрывает поток.

9. [x] **Сетевая политика и секреты**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - src/OllamaAgent.App/Domain/ToolPolicy.cs
        - src/OllamaAgent.App/Infrastructure/Mcp/McpServerHost.cs
        - SECURITY.md
    - Удалённые серверы под флагом сети (`AllowNetwork`/`AllowRemoteMcp`), https вне localhost, токены только через `${ENV}` или промпт, значения не попадают в NDJSON-лог, ограничение размера тела ответа по образцу `OllamaClient.ReadLimitedAsStringAsync`.
    - Готово: `McpToolBridge.LoadAsync(configs, policy)` пропускает удалённые серверы, когда политика запрещает
      сеть или удалённый MCP, и когда url не https, кроме loopback (`McpServerConfig.IsLoopback`); причина
      уходит в `IAppLogger` с категорией `mcp`. Секреты живут только в `${ENV}`/`Headers` и в `Env` дочернего
      процесса; в NDJSON-лог не пишутся ни аргументы, ни вывод инструментов. Ограничение размера тела ответа
      обеспечивает `ToolOutputLimiter` на результате вызова.

10. [x] **Бюджет контекста и фильтры инструментов**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - src/OllamaAgent.App/Domain/Constants.cs
        - src/OllamaAgent.App/Domain/AgentTools.cs
        - src/OllamaAgent.App/Domain/Mcp/McpToolPlugin.cs
    - Лимит числа инструментов в одном запросе, enabled/disabled tools на сервер, предсказуемый порядок усечения.
    - Готово: `Constants.MaxToolsPerRequest = 64`, `AgentTools.GetDefinitions` отдаёт сначала встроенные
      инструменты, затем плагины в порядке регистрации и обрезает хвост; `McpServerConfig.IsToolAllowed`
      применяет `enabledTools`/`disabledTools` сервера до регистрации плагина.

## Волна 3. Навыки (Agent Skills)

11. [x] **Каталог навыков**
    - Навыки: koda-coder, writing-tests, research
    - Файлы:
        - src/OllamaAgent.App/Domain/Skills/Skill.cs (новый)
        - src/OllamaAgent.App/Domain/Skills/SkillFrontmatterParser.cs (новый)
        - src/OllamaAgent.App/Domain/Skills/SkillCatalog.cs (новый)
        - tests/OllamaAgent.Tests/SkillCatalogTests.cs (новый)
    - Парсер YAML-подмножества без внешнего пакета; валидация по спецификации; скан каталогов app-level и project-level, приоритет проектного, лимиты размеров.
    - Готово: `SkillFrontmatter.TryParse` разбирает `key: value`, блочные скаляры `|`/`>` и dash-списки;
      `SkillCatalog.Load` сканирует корни в порядке приоритета (первый победитель по имени), пропуская
      `.git`/`node_modules`/`bin`/`obj`, с лимитами 100 навыков и 512 КБ на файл; невалидные каталоги попадают
      в `Errors` и не роняют загрузку; `SkillCatalogProvider` хранит текущий каталог и поднимает `Changed`.

12. [x] **Прогрессивное раскрытие навыков**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - src/OllamaAgent.App/Domain/Skills/SkillTools.cs (новый)
        - src/OllamaAgent.App/Domain/SystemPromptBuilder.cs
        - src/OllamaAgent.App/Domain/AgentTools.cs
    - В системный промпт — только индекс (name + description, с лимитом); встроенный инструмент `skill {name}` отдаёт тело `SKILL.md`; чтение `references/`/`assets/` — через `PathGuard` в пределах каталога навыка. `allowed-tools` в v1 — справочно (YAGNI).
    - Готово: `SystemPromptBuilder` отдаёт не более 40 строк индекса и счётчик остальных; `SkillTools`
      регистрируется как `skills__skill` (значит проходит через approval), читает тело навыка или один ресурс,
      разрешая путь через `PathGuard` относительно каталога навыка; результат помечен `[Untrusted external
      content]` и ограничен `ToolOutputLimiter`; выключенный навык недоступен инструменту.

13. [x] **UI навыков**
    - Навыки: koda-coder
    - Файлы:
        - src/OllamaAgent.App/UI/ViewModels/MainViewModel.Skills.cs (новый partial)
        - src/OllamaAgent.App/UI/MainWindow.axaml
        - src/OllamaAgent.App/UI/Resources/Strings.ru.axaml, Strings.en.axaml
    - Список навыков с источником и состоянием, вкл/выкл, «обновить», ошибки парсинга.
    - Готово: секция «Навыки» в `MainWindow.axaml` (чекбоксы `SkillOptionViewModel`, кнопка «↻» →
      `RefreshSkillsCommand`, строки ошибок с путём и подсказкой); `MainViewModel.Skills.cs` — partial с
      коллекциями `Skills`/`SkillErrors`, `LoadSkills()` при инициализации и `Disable(...)` при выключении;
      ключи `Strings.SectionSkills`/`Strings.SkillsRefresh` в обоих словарях.

## Волна 4. Документация и релиз

14. [x] **Документация, версия и гейты**
    - Навыки: koda-coder, requesting-code-review, finishing-a-development-branch
    - Файлы:
        - README.md, SECURITY.md, ROADMAP.md
        - docs/MCP.md, docs/SKILLS.md (новые)
        - Directory.Build.props (0.8.0)
        - tests/OllamaAgent.Acceptance/AcceptanceScenario.cs
    - Разделы про MCP и навыки, новые угрозы (дочерний процесс, удалённый контент, prompt injection через вывод инструментов), acceptance-шаг с фейковым MCP-сервером, прогон `tools/verify-docs.ps1` и всех гейтов.
    - Готово: `docs/MCP.md` и `docs/SKILLS.md` описывают формат, безопасность и ограничения; `SECURITY.md`
      получил разделы «MCP servers» и «Skills»; `README.md` и `ROADMAP.md` — возможности и таблицу задач;
      версия 0.8.0 в `Directory.Build.props`; acceptance-шаг `Step8_McpServerToolReachesTheModel` проходит
      путь от `mcp.json` до списка инструментов UI. `tools/verify-docs.ps1` починен: он падал, когда bump
      версии ещё не закоммичен (`git log -S` возвращает пустоту).
    - Гейты: format ✅, whitespace ✅, Release build 0/0 ✅, 768 unit + 8 acceptance ✅, coverage 91.56% ✅,
      `verify-docs.ps1` ✅.

## Итог

Все 14 задач волн 0–4 закрыты. Волна 5 (OAuth 2.1/PKCE, `resources`/`prompts` MCP, ограничение инструментов
навыком через `allowed-tools`, интеграционная проверка удалённого сервера реальным сервером) вынесена за
пределы v0.8.0.

## Волна 5. MCP: ресурсы, промпты, OAuth; навыки: allowed-tools (v0.9.0)

15. [x] **Ресурсы и промпты MCP как инструменты**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - src/OllamaAgent.App/Domain/Mcp/McpServerConnection.cs
        - src/OllamaAgent.App/Domain/Mcp/McpServerHost.cs
        - src/OllamaAgent.App/Domain/Mcp/McpToolPlugin.cs
        - src/OllamaAgent.App/Domain/Mcp/McpToolBridge.cs
        - src/OllamaAgent.App/Infrastructure/Mcp/SdkMcpClientFactory.cs
        - tests/OllamaAgent.Tests/McpServerHostTests.cs, McpToolPluginTests.cs, McpToolBridgeTests.cs
    - `IMcpServerConnection` получает `ListResourcesAsync`/`ReadResourceAsync`/`ListPromptsAsync`/
      `GetPromptAsync`; хост кэширует списки и проксирует вызовы с таймаутом и повтором. Плагин сервера
      добавляет `list_resources`/`read_resource`/`list_prompts`/`get_prompt` только когда сервер их объявляет.

16. [x] **OAuth 2.1/PKCE для удалённых MCP-серверов**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - src/OllamaAgent.App/Domain/Mcp/McpServerConfig.cs (блок `oauth`)
        - src/OllamaAgent.App/Domain/Mcp/McpConfigStore.cs (чтение/запись)
        - src/OllamaAgent.App/Infrastructure/Mcp/LoopbackOAuthCallbackHandler.cs (новый)
        - src/OllamaAgent.App/Infrastructure/Mcp/SdkMcpClientFactory.cs
        - tests/OllamaAgent.Tests/LoopbackOAuthCallbackHandlerTests.cs (новый)
    - Конфиг `oauth: { clientId, clientSecret, scopes, redirectUri }` с `${ENV}`; SDK-шный
      `ClientOAuthOptions.AuthorizationCallbackHandler` обслуживается loopback-слушателем
      `HttpListener` на `127.0.0.1`, который открывает браузер и принимает код с таймаутом и отменой.

17. [x] **`allowed-tools` навыка как ограничение вызовов**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - src/OllamaAgent.App/Domain/Skills/SkillToolRestriction.cs (новый)
        - src/OllamaAgent.App/Domain/Skills/SkillTools.cs
        - src/OllamaAgent.App/Domain/AgentTools.cs
        - src/OllamaAgent.App/AgentOrchestrator.cs
        - src/OllamaAgent.App/Application/AgentRuntimeFactory.cs
        - tests/OllamaAgent.Tests/SkillToolRestrictionTests.cs (новый), SkillToolsTests.cs
    - Чтение навыка с `allowed-tools` включает ограничение на текущий запуск; `AgentTools` фильтрует
      схемы и отклоняет вызовы вне списка; `AgentOrchestrator.RunAsync` сбрасывает ограничение в начале.

18. [x] **Интеграционная проверка удалённого сервера**
    - Навыки: koda-coder, writing-tests
    - Файлы:
        - tests/OllamaAgent.Tests/McpRemoteIntegrationTests.cs (новый)
    - Минимальный Streamable HTTP сервер на `HttpListener` (initialize, notifications/initialized,
      tools/list, tools/call) проверяет `SdkMcpClientFactory.ConnectAsync` без реального npx/HTTP.

**Гейты волны 5:** format ✅, whitespace ✅, Release build 0/0, unit + acceptance, coverage-gate 85%,
`verify-docs.ps1`.


## Порядок и зависимости

1 → 2 → 3 (фундамент) → 4 → 5 → 6 → 7 (локальный MCP) → 8 → 9 → 10 (удалённый MCP) → 11 → 12 → 13 (навыки) → 14.
Задачи 11–13 технически независимы от 8–10 и могут идти параллельно.

## Принятые решения

- MCP-клиент живёт в существующем проекте `OllamaAgent.App` (без отдельной сборки).
- OAuth 2.1/PKCE отложен: сначала `Authorization: Bearer` через заголовки и `${ENV}`.
- Навыки и MCP-конфиг — отдельные файлы, поэтому `AgentSettings.SchemaVersion` не мигрируется (новые поля `ToolPolicy` читаются по умолчанию).
- `allowed-tools` у навыков в v1 не ограничивает вызовы, а отображается как справка.
