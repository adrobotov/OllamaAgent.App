# Roadmap

План развития Ollama Agent — кроссплатформенного desktop-агента на C#/.NET 10 и Avalonia для локальных моделей Ollama.

Текущая версия: **v0.9.0**
Текущий статус: этапы 0–5 закрыты; в v0.8.0 добавлены MCP-серверы (локальные и удалённые) и навыки Agent Skills; в v0.8.1 — ресурсы и промпты MCP, OAuth 2.1, `allowed-tools`, подпись архивов cosign и исправления релизных пайплайнов всех шести платформ; в v0.9.0 — параметры генерации, `keep_alive`, `num_ctx`, информация о модели и загруженных моделях, мультимодальность (изображения и вложения), индикатор контекста и улучшенная суммаризация. Подпись MSIX и `.deb` не планируется: бюджета на сертификаты нет.
Проверено на HEAD `6eb93b8`: 848 unit- и 8 acceptance-тестов, покрытие домена 89.46%, уязвимых пакетов нет.

## v0.9.0 — параметры генерации, модель и контекст, мультимодальность

| # | Задача | Статус |
|---|---|---|
| 6 | Параметры генерации (`temperature`, `top_p`, `num_ctx`, `num_predict`, `seed`) и `keep_alive` в `/api/chat`; миграция настроек v2 → v3 | ✅ |
| 7 | UI настроек генерации: валидация, подсказки, сброс к дефолтам | ✅ |
| 8 | Информация о модели (`/api/show`), список загруженных моделей (`/api/ps`), выгрузка (`keep_alive: 0`) | ✅ |
| 9 | Мультимодальность: изображения (vision) и вложения текстовых файлов с лимитами; хранение в диалоге | ✅ |
| 10 | UI вложений: прикрепление, чипы с удалением, отображение в карточке сообщения | ✅ |
| 11 | Индикатор `prompt tokens / num_ctx`, предупреждение при 85%, суммаризация с сохранением пар assistant/tool | ✅ |

## v0.8.1 — MCP: ресурсы, промпты, OAuth; навыки: allowed-tools; подпись архивов

| # | Задача | Статус |
|---|---|---|
| 15 | Ресурсы и промпты MCP: `list_resources`/`read_resource`/`list_prompts`/`get_prompt`, кэш на соединение | ✅ |
| 16 | OAuth 2.1: блок `oauth` в `mcp.json`, loopback-возврат, `${ENV}` для секретов | ✅ |
| 17 | `allowed-tools` навыка ограничивает набор инструментов на текущий запуск | ✅ |
| 18 | Интеграционный тест Streamable HTTP сервера (initialize, tools/list, tools/call) | ✅ |
| 19 | Подпись архивов cosign (вариант B): ключ в секретах, `<архив>.sigstore.json` рядом с архивом | ✅ |

## v0.8.0 — MCP и навыки

| # | Задача | Статус |
|---|---|---|
| 1 | Динамический реестр плагинов, нейминг `<server>__<tool>`, approval для внешних инструментов | ✅ |
| 2 | `ISystemPromptBuilder` и системный блок, не попадающий в сохраняемый диалог | ✅ |
| 3 | Конфигурация `mcp.json` (`mcpServers`), глобальная и проектная, карантин повреждённого файла | ✅ |
| 4 | `McpServerHost`: stdio, кеш инструментов, вызовы, backoff-переподключение | ✅ |
| 5 | Мост MCP-инструментов в реестр и обновление списка в UI | ✅ |
| 6 | UI управления MCP-серверами в настройках | ✅ |
| 7 | Удалённые серверы: Streamable HTTP/SSE, `AutoDetect`, заголовки, `${ENV}` | ✅ |
| 8 | Сетевая политика: `AllowNetwork`/`AllowRemoteMcp`, https вне loopback, секреты | ✅ |
| 9 | Бюджет контекста: не больше 64 инструментов в запросе, allowlist на сервер | ✅ |
| 10 | Каталог навыков: парсер frontmatter, приоритет проекта, лимиты размеров | ✅ |
| 11 | Прогрессивное раскрытие: индекс в промпте, инструмент `skills__skill`, `PathGuard` для ресурсов | ✅ |
| 12 | UI навыков: список, источник, вкл/выкл, пересканирование, ошибки | ✅ |

Документация: `docs/MCP.md`, `docs/SKILLS.md`; угрозы описаны в `SECURITY.md`.

## Sprint 1 — стабилизация рабочего дерева

- ✅ `FakeOllamaHandler` больше не добавляет дефолтный ответ в очередь; каждый acceptance-тест явно задаёт ответы.
- ✅ Acceptance-сценарии изолируют `OLLAMA_AGENT_APPDATA`, поэтому session/project state не перетекает между тестами.
- ✅ `dotnet test tests/OllamaAgent.Acceptance/OllamaAgent.Acceptance.csproj --configuration Release` → 7/7 зелёных.
- ✅ Полный прогон гейтов: format, whitespace, Release build, все тесты, vulnerable packages.
- ✅ Рабочее дерево чистое: диф разложен по коммитам, GitVerse release-workflow переписан по документации платформы.

## Sprint 3 — финальная полировка перед v1.0

- ✅ DI через `Microsoft.Extensions.DependencyInjection` (3.2)
- ✅ Авто-changelog из conventional commits, унифицирован для всех платформ (5.6)
- ✅ Legacy `ToolArgumentParser.argument` задокументирован, удаление запланировано на v1.0 (3.4)
- ✅ Artifact signing policy документирована (`docs/SIGNING.md`), реализация отложена (5.5)
- ✅ ROADMAP синхронизирован: все пункты Волны 3 закрыты

## Sprint 2 — CI hardening и документация

- ✅ Dependency vulnerability scan в CI (GitHub, GitLab, GitFlic, SourceCraft)
- ✅ SBOM (CycloneDX) генерация в релизных пайплайнах
- ✅ Smoke test опубликованных архивов (checksum verification, assembly validation)
- ✅ SECURITY.md и CONTRIBUTING.md созданы
- ✅ Все CI-пайплайны синхронизированы: vulnerability scan в verify, smoke+SBOM в publish

## Этап F (гигиена после v0.6.1)

- Удалён мёртвый `OllamaOptions` из `Domain/Models.cs` (единственное упоминание — объявление).
- `ToolArgumentParser.argument` задокументирован как legacy-совместимость; удаление — этап 3.4.
- Императивные диалоги `MainWindow` (`PromptAsync`, `ShowWorkflowAsync`, approval-окна) вынесены в `UI/DialogWindows.cs`; `MainWindow.axaml.cs` — 124 строки.
- Раздел «Текущая структура» синхронизирован с фактическими размерами файлов; убраны дубли строк.
- Реализован SQLite FTS5-индекс для `project_docs_search` (пункт 4.2).
- Добавлен `HtmlSanitizer` для безопасной обработки HTML из ответов модели (пункт 4.1).
- Создан acceptance-проект `tests/OllamaAgent.Acceptance` с 7-шаговым сценарием (пункт 5.1).
- Acceptance-проект заработал и добавлен в `OllamaAgent.slnx`: `xunit 2.9.3` заменён на `xunit.v3 3.2.2`, потому что `Avalonia.Headless.XUnit` приносит v3-протокол, а адаптер запускал его против v2-сборки. Тесты больше не пишут в реальный `%APPDATA%\OllamaAgent`: `AppPaths` уважает переменную `OLLAMA_AGENT_APPDATA`, а `TestEnvironment` подменяет её временным каталогом.
- `async void` в `MainWindow` больше не роняет процесс: `InitializeAsync` ловит любые исключения (узкий фильтр их пропускал), `OnClosing` завершает закрытие окна в `finally` даже при ошибке сохранения сессии.
- Добавлен crash reporter в `Program.cs`: `AppDomain.UnhandledException` и `TaskScheduler.UnobservedTaskException` пишут в `app.ndjson` с категорией `crash`; замок `FileAppLogger` стал статическим, чтобы process-wide и оконный логгер не перебивали друг друга.
- Fire-and-forget задачи из property-хуков (`OnSearchQueryChanged`, `OnSelectedConversationChanged`, `OnSelectedProjectChanged`) наблюдаются через `LogIfFaulted` — неожиданная ошибка попадает в лог, а не умирает вместе с задачей.
- Имя модели по умолчанию вынесено в `AgentSettings.DefaultModel` (ранее литерал `"llama3.2"` в четырёх местах).
- `Microsoft.Data.Sqlite` 9.0.0 → 11.0.0: транзитивная уязвимость `SQLitePCLRaw.lib.e_sqlite3` (GHSA-2m69-gcr7-jv3q) закрыта, подавление `NU1903` удалено, `dotnet list package --vulnerable --include-transitive` пусто. Avalonia 12.1.5 → 12.2.1, Markdig 1.1.2 → 1.6.0, LiveMarkdown.Avalonia(.Math) 2.7.0 → 2.8.0.

### Волна 2 — функциональность (v0.7.0)

| # | Задача | Файлы | Статус |
|---|---|---|---|
| 4.2 | Индекс документации (SQLite FTS5) вместо линейного скана `project_docs_search`; инкрементальная переиндексация по mtime | `DocumentationIndex.cs`, `AgentTools.cs` | ✅ |
| 4.1 | Safe-обработка HTML из ответов модели + fallback LaTeX | `HtmlSanitizer.cs` | ✅ |
| 5.1 | Acceptance-проект на `Avalonia.Headless.XUnit` (7-шаговый сценарий) | `tests/OllamaAgent.Acceptance/` | ✅ |

### Волна 3 — путь к v1.0 (v0.8.0)

| # | Задача | Статус |
|---|---|---|
| 5.2 | `dotnet audit` в CI | ✅ Sprint 2 |
| 5.4 | SBOM (CycloneDX) | ✅ Sprint 2 |
| 5.6 | Авто-changelog из conventional commits (унифицировать все платформы) | ✅ Sprint 3 |
| 5.3 | Smoke test опубликованных архивов | ✅ Sprint 2 |
| 5.7 | SECURITY.md, CONTRIBUTING.md | ✅ Sprint 2 |
| 3.2 | DI через `Microsoft.Extensions.DependencyInjection` | ✅ Sprint 3 |
| 3.4 | Legacy `ToolArgumentParser.argument` задокументирован, удаление — v1.0 | ✅ Sprint 3 |
| 5.5 | Подпись артефактов — policy документирована, реализация отложена | ✅ Sprint 3 |

Этап A (v0.5.2): `.codeassistant/` добавлен в `.gitignore`; `ProjectStore` переживает повреждённый `projects.json` (карантин) и исчезнувший рабочий каталог (fallback на текущий); `AgentSettings` возвращает дефолты при ошибке чтения; настройки и проекты пишутся через общий `AtomicFileStore`; `project_analyzer` терпит дубликаты свойств в условных `PropertyGroup`; UI-обработчики логируют ошибки.

Этап B (v0.5.3): изоляция запуска агента — события стриминга подписываются на время одного запуска и отсекаются по версии запуска, поэтому отменённый или устаревший запуск больше не пишет в диалог, открытый после смены проекта; закрытие окна отменяет активный запуск и дожидается его завершения до освобождения runtime; `OllamaClient` не повторяет streaming-запрос, если часть ответа уже отдана (устранены дубли текста при transient-ошибке); санитизация имён диалогов вынесена в `ConversationNaming`; исправлена иконка `Assets/appicon.ico` (в заголовке ICO `dwBytesInRes` был равен 0), из-за которой окно настроек падало на `LoadDefaultIcon` с `Unable to load bitmap from provided data`.

Этап C (v0.5.4): `MainWindow` переведён на data binding — сообщения, карточки инструментов и стриминговый ответ рендерятся через `ItemsControl` к `ConversationItems` (типизированные `DataTemplate`), списки диалогов/проектов/моделей/инструментов/журнала привязаны к коллекциям VM, обработчики заменены командами, привязки скомпилированы; `MainWindow.axaml.cs` сократился с 956 до 247 строк, логика ушла в `MainViewModel` и его partial-файлы.

Этап D (v0.6.0): функциональность из этапа 4. `AgentSettings` получил `SchemaVersion` и миграции (v1 → v2: файл без поля версии считается v1, пустая модель падает на `llama3.2`); состояние рабочего места — активный проект, открытый диалог и позиция скролла — сохраняется в `session.json` через `SessionStore` и восстанавливается при старте (в т.ч. прокрутка во view); добавлен стабильный API расширений `IToolPlugin` с регистрацией схем в `AgentTools` (встроенные инструменты не перекрываются, к плагинам применяются политика `EnabledTools` и approval). Пункты 4.1 (LaTeX/HTML) и 4.2 (SQLite FTS) отложены.

Этап E (v0.6.1): настройка Ollama-сервера. `OllamaAddress` — единая нормализация и отображение адреса: `TryNormalize` валидирует и форматирует абсолютный http/https URI с trailing slash, `DisplayName` показывает `host:port` для панели; `Validate` не молча подменяет адрес дефолтным, а возвращает причину; диалог опрашивает введённый адрес (по фокусу, Enter и «↻»), модель редактируема, сохранение не блокируется недоступным сервером; `MainViewModel` перезагружает настройки и пересоздаёт рантайм без перезапуска; панель показывает реальный адрес; `MainWindow.axaml` привязан к `OllamaEndpoint` вместо литерала.

---

## План на следующий рабочий день

### Этап 3.3 завершён: `AgentTools.cs` 1333 → 303 строк

| Шаг | Результат |
|---|---|
| 3.1a | ✅ `CommunityToolkit.Mvvm` 8.4.2; `UI/ViewModels/ConversationViewModel.cs` (45 строк) держит историю, путь, заголовок, `LoadVersion`. |
| 3.3 | ✅ 10 новых классов в `Domain/`, `AgentTools.cs` — 303 строки, критерий «нет файлов > 400» для `Domain/` выполнен. |

Извлечено из `AgentTools` (каждое — отдельным коммитом, все гейты зелёные перед каждым):

| Класс | Строк | Что держит |
|---|---|---|
| `GitCommandPolicy` | 314 | классификация git-операций, allowlist подкоманд, запрет флагов, сборка аргументов |
| `ShellArgumentParser` | 187 | разбор командной строки, отказ при shell-композиции |
| `ToolApprovalRules` | 149 | превью вызова, ключ approval, нужен ли approval, можно ли «всегда разрешать» |
| `ProjectScanner` | 129 | обход дерева, метаданные `.csproj`, поиск по документации |
| `BuildTools` | 114 | command/terminal, toolchain, build, project_test |
| `ExecutableLocator` | 74 | поиск в PATH, allowlist билд-тулов, платформенная подсказка |
| `FileSystemTools` | 73 | list-or-read, read, write, mkdir |
| `ProcessRunner` | 59 | запуск одного исполняемого файла без shell, таймаут, kill по отмене |
| `ToolOutputLimiter` | 47 | ограничение вывода строки и потока (были дубли) |
| `ToolPathPolicy` | 19 | общий вход в `PathGuard` для всех семейств инструментов |

Побочный эффект: `ToolArgumentParser` в `Models.cs` пополнился тремя читателями JSON-аргументов, которые раньше были приватными в `AgentTools`.

### Этап 3.1b завершён: `MainWindow` переведён на data binding

`MainWindow.axaml.cs` — 956 → 247 строк. Окно стало тонким слоем: оно реализует `IUiInteraction` (диалоги, файловые пикеры, буфер обмена, подтверждения), а состояние и логика — в `MainViewModel` (partial-файлы `MainViewModel.cs`, `.Agent.cs`, `.Conversations.cs`, `.Projects.cs`, `.Workflow.cs`, каждый < 400 строк).

- Сообщения, карточки инструментов и стриминговый ответ рендерятся через `ItemsControl`, привязанный к `ConversationItems` (типизированные `DataTemplate` для `MessageViewModel`, `ToolCardViewModel`, `StreamingMessageViewModel`) — вместо императивного `Messages.Children`.
- Списки диалогов, проектов, моделей, инструментов и журнала workflow привязаны к коллекциям VM.
- Обработчики `Click`/`SelectionChanged` заменены командами (`SendCommand`, `NewChatCommand`, `RetryToolCommand`, …) и привязками `SelectedItem`/`Text`/`IsChecked`.
- Привязки скомпилированы (`x:CompileBindings="True"`), поэтому имена свойств проверяются на этапе сборки.
- `MainViewModel` исключён из coverage-gate как UI-оркестрация: строки покрываются acceptance-тестами на `Avalonia.Headless` (пункт 5.1 закрыт), а не unit-тестами; чистые item-модели покрыты unit-тестами.
- Критерий этапа 3 выполнен: **нет ни одного файла > 400 строк**.

**3.2 DI** и **3.4** (`ToolArgumentParser.argument`) — отложены намеренно.

### Гейты (повторять перед каждым коммитом)

`dotnet format OllamaAgent.slnx --verify-no-changes`, `git -c core.whitespace=cr-at-eol diff --check`, Release build, `dotnet test`. Коммиты — атомарные, conventional commits, push в `mos-hub` и `origin`.

Заметка по окружению: `git diff --check` без `core.whitespace=cr-at-eol` локально ругается на CR в CRLF-файлах (`HttpClientProvider.cs`, `AgentRuntimeFactory.cs`) — это не реальные пробелы, конвертацию в LF не делать. В CI шаг проходит на чистом checkout.

Наблюдение: при одной из сборок `Assets/appicon.ico` и `appicon.png` изменились в рабочем дереве (3652 → 6290 и 3630 → 8753 байт) без моего участия. Повторные Debug/Release/`--no-incremental` сборки этого не воспроизвели, файлы откачены и закоммичены в исходном виде. Если эффект вернётся — подозревать оптимизацию изображений в Avalonia Accelerate.

---

## Текущее состояние

### Что работает на HEAD (`6eb93b8`)

- Чат с Ollama через streaming API с индикатором токенов и скорости.
- 24 инструмента: файловая система, процессы, shell/терминал (через allowlist), Git/GitHub (read-only + write с approval), компиляторы, web search, анализатор проекта.
- Расширенная политика безопасности: разрешённые каталоги, запрет shell-композиции, allowlist команд, `Always allow` по операции, запрет опасных git-флагов, отключение hooks.
- Типизированные JSON-схемы аргументов инструментов.
- Проекты и диалоги: `ConversationStore` с JSON round-trip, переименование, удаление, экспорт/импорт, поиск.
- Workflow-журнал и подтверждение плана.
- Окно настроек с валидацией; `AgentSettings` + `ToolPolicy`.
- NDJSON-логирование.
- CI: GitHub Actions (build, test, release со smoke-тестом и SBOM, packaging с MSIX и `.deb`), GitLab CI/CD (сверка тега, coverage, checksums, publish), SourceCraft, GitFlic, GitVerse (релиз через Public API платформы).
- Self-contained релизы для Windows x64, Linux x64/ARM64, macOS ARM64/x64; поверх них — установщики `.msix` (Windows 10 1809+) и `.deb` (Debian/Ubuntu), собираемые workflow `packaging.yml` и прикрепляемые к опубликованному релизу GitHub.
- Проверка обновлений: `UpdateChecker` читает GitHub Releases API при старте и показывает баннер со ссылкой на скачивание; при любой сетевой ошибке проверка молча отключается.
- UI-подписи главного окна вынесены в `UI/Resources/Strings.ru.axaml`/`Strings.en.axaml`; язык выбирается по `CultureInfo.CurrentUICulture`, fallback — русский.
- Гейты на HEAD: format ✅, whitespace ✅, Release build 0/0 ✅, 848 unit + 8 acceptance ✅, coverage 89.46% при пороге 85% ✅, уязвимых пакетов нет ✅.

### Актуальные риски и долги

| # | Проблема | Файлы | Статус |
|---|---|---|---|
| 1 | ~~Легаси-обёртка `ToolArgumentParser.argument` жива, удаление обещано в v1.0~~ | `Domain/Models.cs` | ✅ Удалена в v0.9.0 (задача 4). |
| 2 | MSIX и `.deb` публикуются без подписи: архивы подписаны cosign, нативному доверию ОС нужны сертификаты | `docs/SIGNING.md` | ❌ Не планируется: бюджета на сертификаты нет. |
| 3 | ~~Установщиков нет: пользователь получает архив, а не `.msix`/`.deb`~~ | `packaging/` | ✅ MSIX и `.deb` собираются `packaging.yml` и прикрепляются к релизу GitHub. |
| 4 | ~~Автообновление не реализовано: о новой версии узнают только из релизов~~ | `Domain/UpdateChecker.cs` | ✅ `UpdateChecker` проверяет GitHub Releases при старте и показывает баннер. |

### Закрытые проблемы рабочей копии

| # | Проблема | Файлы | Статус |
|---|---|---|---|
| 1 | ~~**25 ошибок компиляции** — мёртвые классы менеджеров (`MessageManager`, `ConversationManager`, `ProjectManager`, `ModelManager`, `RunManager`) не подключены; `ListBox.Children` не существует в Avalonia~~ | `src/OllamaAgent.App/UI/*.cs` | ✅ Менеджеры удалены, сборка зелёная. |
| 2 | ~~**Обрыв стриминга** на ~1024 токенах — `MaxTokenCount = 1024` не сбрасывается; любой ответ длиннее падал с `InvalidDataException`~~ | `OllamaStreamingParser.cs` | ✅ Заменено на лимит буфера 1 МБ; тест на 5 000 чанков проходит. |
| 3 | ~~**Иконка не резолвится** — `Icon="avares://..."` в XAML, но `Assets/` не были включены в `AvaloniaResource`~~ | `MainWindow.axaml`, `OllamaAgent.App.csproj` | ✅ `AvaloniaResource` + `ApplicationIcon` добавлены; регрессия покрыта `ApplicationEmbedsWindowIconAsset`. |
| 4 | ~~**Синхронный `await using` в `SaveValueAsync`** — `DisposeAsync()` без `ConfigureAwait(false)` постит continuation в SyncContext, убивая тестовый хост на Windows~~ | `ConversationStore.cs`, `Project.cs`, `AgentSettings.cs`, `AgentTools.cs` | ✅ Заменено на синхронный `using var` для локальных файлов. |
| 5 | ~~**Незакоммиченный рефакторинг** — изменённые/удалённые файлы, неотслеживаемые директории (`Domain/`, `UI/`, `Assets/`)~~ | Рабочая копия | ✅ Закоммичено и отправлено в `mos-hub` и `origin` (этап 0). |
| 6 | ~~**GitVerse release-workflow не соответствовал документации платформы** — `gh`/`GITHUB_*`, неверный host и схема авторизации, `.sha256` как ассеты, вызов функции до объявления~~ | `.gitverse/workflows/release.yml` | ✅ Переписан по Public API, секрет `RELEASE_API_KEY`, `SHA256SUMS.txt`, лимит 30 минут (шаг P0). |

---

## Бэклог

### Этап 0. Вернуть зелёную сборку (блокирует всё) — ✅ ВЫПОЛНЕН

**Приоритет:** критический.

| # | Задача | Файлы | Статус |
|---|---|---|---|
| 0.1 | Удалить 5 неиспользуемых менеджеров (`MessageManager`, `ConversationManager`, `ProjectManager`, `ModelManager`, `RunManager`) | `src/OllamaAgent.App/UI/*.cs` | ✅ |
| 0.2 | Исправить `OllamaStreamingParser`: заменить `MaxTokenCount` на лимит размера буфера (1 MiB) | `OllamaStreamingParser.cs`, `Constants.cs` | ✅ |
| 0.3 | Добавить тесты на регрессию парсера: 5 000 чанков, переполнение буфера, `depth < 0`, обрыв в середине JSON | `AgentTests.cs` | ✅ 4 теста |
| 0.4 | Иконка: `<AvaloniaResource Include="Assets\**" />` + `<ApplicationIcon>` в csproj; регрессия на embedded-манифест | `OllamaAgent.App.csproj` | ✅ |
| 0.5 | Очистить `artifacts/` (1.8 ГБ) и добавить `artifacts/` в `.gitignore` | `.gitignore` | ✅ |
| 0.6 | Починить `await using` без `ConfigureAwait(false)` в файловых операциях (крэш тестового хоста на Windows) | `ConversationStore.cs`, `Project.cs`, `AgentSettings.cs`, `AgentTools.cs` | ✅ |

**Готово — проверено:**
- `dotnet build OllamaAgent.slnx --configuration Release` → 0 ошибок, 0 предупреждений
- `dotnet test OllamaAgent.slnx --configuration Release` → 199 зелёных
- `dotnet format OllamaAgent.slnx --verify-no-changes` → exit 0
- `git diff --check` → exit 0

**Следующий шаг:** закоммитить рефакторинг (`Domain/`, `UI/`, `Constants.cs`, `Assets/`, правки парсера и тесты) атомарными коммитами и удалить легаси-дубли в корне `src/OllamaAgent.App/`.

---

### Этап 1. Надёжность протокола (0,5–1 день) — ✅ ВЫПОЛНЕН

| # | Задача | Файлы | Статус |
|---|---|---|---|
| 1.1 | Ограничить таймауты транспорта вместо `Timeout.InfiniteTimeSpan` | `Constants.cs`, `HttpClientProvider.cs`, `AgentRuntimeFactory.cs`, `IdleTimeoutStream.cs` | ✅ См. примечание ниже. |
| 1.2 | Ограничить чтение тела HTTP-ошибки в `EnsureSuccessAsync` (защита от OOM) | `OllamaClient.cs` | ✅ Лимит 4096 символов + суффикс `…[truncated]`. |
| 1.3 | Вынести `ExecuteStepAsync` из `AgentOrchestrator.RunAsync` и `RetryToolAsync` в один метод | `AgentOrchestrator.cs` | ✅ Убрано 46 строк дублей, поведение сохранено. |
| 1.4 | Закрыть пустой пункт интеграционных тестов: «запрос без tools» | `AgentTests.cs` | ✅ Уже покрыт (`RunsWithoutToolsWhenNoneEnabled`, `StopsRepeatedToolCallsWithFinalAnswer`); добавлено 7 тестов на таймауты. |

**Примечание к 1.1.** Свойств `SocketsHttpHandler.ResponseHeadersReadTimeout` и `ReadDataTimeout` в .NET 10 **нет** — задача в исходной формулировке невыполнима (dotnet/runtime#36268 не закрыт). Реализовано доступными средствами, все четыре границы конечны:

| Граница | Значение | Механизм |
|---|---|---|
| Установка соединения | 10 с | `SocketsHttpHandler.ConnectTimeout` |
| Ожидание HTTP-заголовков | 5 мин | связанный `CancellationTokenSource.CancelAfter` в `OllamaClient.SendAsync` (Ollama молчит, пока грузит модель) |
| Пауза между байтами тела | 2 мин | `IdleTimeoutStream` — лимит на одно чтение, не на весь стрим |
| Общее время запроса | 60 мин | `HttpClient.Timeout` вместо `InfiniteTimeSpan` |

Превышение паузы чтения/ожидания заголовков даёт `TimeoutException` (повтор не выполняется), отмена пользователем остаётся `OperationCanceledException`.

**Готово — проверено:**
- `dotnet build OllamaAgent.slnx --configuration Release` → 0 ошибок, 0 предупреждений
- `dotnet test OllamaAgent.slnx --configuration Release` → 206 зелёных
- `dotnet format OllamaAgent.slnx --verify-no-changes` → exit 0
- Тесты проверяются мутацией: с отключённым `IdleTimeoutStream.Wrap` падают 2 теста.

**Следующий шаг:** этап 3 — вынести `ViewModel` из `MainWindow` (декомпозиция UI).

---

### Этап 2. Тесты и покрытие (2 дня)

| # | Задача | Файлы |
|---|---|---|
| 2.1 | ~~Интеграционный тест: один и несколько tool calls~~ — закрыто на этапе 1 (`ExecutesModelToolCallBeforeFinalAnswer`, `ExecutesAllToolCallsFromSingleResponse`) | `AgentTests.cs` |
| 2.2 | ~~Интеграционный тест: выбранный набор tools~~ — закрыто на этапе 1 (`SendsOnlyEnabledTools`) | `AgentTests.cs` |
| 2.3 | ~~Разбить `AgentTests.cs` по зонам~~ — ✅ сделано: 2738 строк → 22 зонных файла + `TestHelpers.cs` (13 расшаренных doubles стали `internal sealed` уровня сборки, были вложенными `private sealed`). 6 легаси-тестов дописаны в существующие `ShellArgumentParserTests` и `IdleTimeoutStreamTests`. Поведение не менялось: 311 тестов, множество имён совпадает с HEAD, покрытие те же 91.94% | `tests/OllamaAgent.Tests/` |
| 2.4 | ~~Coverage gate в CI (старт — 60% lines)~~ — ✅ сделано строже плана: порог 85% **по домену**, Avalonia-слой (`MainWindow`, `SettingsWindow`, `ProjectWindow`, `App`, `Program`) исключён списком в `tools/coverage-gate.cs`, счёт исключённых строк печатается в отчёте. Фактическое покрытие домена сейчас — 92.0%. Gate подключён в GitHub (`test.yml`) и GitLab (`.gitlab-ci.yml`) | `tools/coverage-gate.cs`, `.github/workflows/test.yml`, `.gitlab-ci.yml` |
| 2.5 | ~~Заменить глухие `catch { }` в UI-обработчиках на логирование~~ — ✅ сделано: в `UI/` и `UI/ViewModels/` не осталось пустых обработчиков; каждый `catch` либо пишет в лог, либо показывает статус пользователю | `UI/MainWindow.axaml.cs` |

---

### Этап 3. Декомпозиция без изменения поведения (3–5 дней)

| # | Задача | Файлы |
|---|---|---|
| 3.1 | `CommunityToolkit.Mvvm` + `MainViewModel` / `ConversationViewModel` / `ProjectViewModel` / `SettingsViewModel`; `MainWindow` → тонкий слой над VM | `UI/ViewModels/`, `MainWindow.axaml.cs` |
| 3.2 | DI через `Microsoft.Extensions.DependencyInjection` вместо ручного `new` в конструкторе окна | `Program.cs`, `App.axaml.cs` |
| 3.3 | Разделить `AgentTools` на `Tools/FileSystem*`, `Tools/Git*`, `Tools/Web*`, `Tools/Build*` + отдельный `GitCommandPolicy`; реестр — `IToolRegistry` | `Domain/AgentTools.cs` → `Tools/*.cs` |
| 3.4 | Убрать легаси-поле `argument` из `ToolArgumentParser` (или задокументировать срок жизни) | `Domain/Models.cs` |
| 3.5 | ~~Зафиксировать рефакторинг: `Domain/`, `UI/`, `Constants.cs`, новые тесты~~ — ✅ закоммичено атомарными коммитами в релизах v0.5.0–v0.5.4 | — |

**Критерий:** ни одного файла > 400 строк; поведение не менялось (все тесты зелёные).

---

### Этап 4. Функциональность (2–3 недели)

| # | Задача | Статус |
|---|---|---|
| 4.1 | Fallback LaTeX + безопасная обработка HTML (хвост v0.3.0) | ✅ v0.7.0 |
| 4.2 | Индекс локальной документации (SQLite FTS) вместо линейного скана `project_docs_search` | ✅ v0.7.0 |
| 4.3 | Стабильный API расширений: `IToolPlugin` + регистрация схем | ✅ v0.6.0 |
| 4.4 | Восстановление сессии: активный проект/диалог/позиция скролла | ✅ v0.6.0 |
| 4.5 | `SchemaVersion` + миграции для `AgentSettings` | ✅ v0.6.0 |

---

### Этап 5. Путь к v1.0 (1–2 недели)

| # | Задача | CI-задача |
|---|---|---|
| 5.1 | Acceptance-проект на `Avalonia.Headless` по 7-шаговому сценарию | ✅ v0.7.0 |
| 5.2 | Dependency-vulnerability scan (`dotnet audit`) | ✅ Sprint 2 |
| 5.3 | Smoke test опубликованных архивов | ✅ Sprint 2 |
| 5.4 | SBOM (`CycloneDX`) | ✅ Sprint 2 |
| 5.5 | Подпись артефактов: cosign с ключом (вариант B), `.sigstore.json` рядом с архивом | ✅ v0.8.1 |
| 5.8 | Authenticode для MSIX и GPG для `.deb` (варианты C, D) | ❌ не планируется: бюджета на сертификаты нет |
| 5.6 | Авто-changelog из conventional commits | ✅ Sprint 3 |
| 5.7 | Пользовательская документация (README, SECURITY.md, CONTRIBUTING.md) | ✅ Sprint 2 |

---

## Тестовая стратегия

### Unit-тесты (601 запуск, зонные файлы и `TestHelpers.cs`)

Числа в таблице — методы; `[Theory]` разворачиваются в несколько запусков.

| Область | Методов | Статус |
|---|---|---|
| AgentTools | 59 | ✅ (часть переехала в `ShellArgumentParser`/`PathGuard`/`GitCommandPolicy`) |
| AgentOrchestrator | 27 | ✅ |
| ConversationStore | 20 | ✅ |
| ConversationNaming | 3 | ✅ |
| OllamaStreamingParser | 10 | ✅ (включая длинный поток в 5 000 чанков) |
| AgentSettings | 11 | ✅ (+2 на миграцию версии схемы) |
| SessionStore | 6 | ✅ (round-trip; corrupt/missing → пусто; нормализация пути и скролла) |
| ToolPlugin (`IToolPlugin`) | 6 | ✅ (виден, выполняется, отклонён; approval; тень на встроенный; пустое имя) |
| OllamaClient | 10 | ✅ (+2 на таймауты заголовков и тела, +1 на отсутствие retry после выдачи контента) |
| ToolApprovalPolicy | 7 | ✅ |
| IdleTimeoutStream | 4 | ✅ |
| WorkflowJournal | 3 | ✅ |
| ProjectStore | 3 | ✅ |
| ShellArgumentParser | 2 | ✅ |
| PathGuard | 1 | ✅ |
| GitCommandPolicy | 1 | ✅ |
| ConversationViewModel | 1 | ✅ |
| ViewModels (item) | 7 | ✅ |
| ChatHistoryActions | 2 | ✅ |
| FileAppLogger | 2 | ✅ |
| MarkdownRenderer | 2 | ✅ |
| UpdateChecker | 10 | ✅ (нет сети / API-ошибка / чужое тело → `null`; отмена вызывающего пробрасывается) |
| MainViewModel (обновление) | 3 | ✅ (баннер появляется после ответа фида; кнопка открывает страницу релиза) |
| UiStrings | 4 | ✅ (наборы ключей ru/en совпадают; в окне не осталось литералов) |
| Прочее (runtime, factory, provider, assets, constants) | 11 | ✅ |


### Integration-тесты

| Сценарий | Статус |
|---|---|
| Успешный streaming через fake HTTP | ✅ |
| Серверная ошибка и malformed JSON | ✅ |
| Отмена запроса | ✅ |
| Retry временных сетевых ошибок | ✅ |
| Один и несколько tool calls | ✅ (`ExecutesModelToolCallBeforeFinalAnswer`, `ExecutesAllToolCallsFromSingleResponse`) |
| Запрос без tools и с выбранным набором tools | ✅ (`RunsWithoutToolsWhenNoneEnabled`, `SendsOnlyEnabledTools`) |
| Зависший сервер: без заголовков / без байтов тела | ✅ (`OllamaClient_TimesOut*`) |
| Обрыв стрима после выдачи контента — повтор не выполняется | ✅ (`OllamaClient_DoesNotRetryStreamingAfterContentWasEmitted`) |

### Acceptance-сценарий

1. Запустить приложение → окно открывается, иконка видна.
2. Подключиться к Ollama → `ConnectionStatus` показывает модели.
3. Отправить сообщение → streaming-ответ, токены, скорость.
4. Выполнить безопасный tool → карточка статуса, результат.
5. Запросить опасный tool → диалог подтверждения, отказ.
6. Остановить генерацию → `OperationCanceledException` обработан.
7. Перезапустить → история и проекты восстановлены.

---

## CI/CD

### GitHub Actions

| Задача | Статус |
|---|---|
| Build (restore, format, whitespace) | ✅ |
| Test (xUnit + coverage) | ✅ |
| Release (версия↔тег, 5 платформ, checksums) | ✅ |
| `dotnet format --verify-no-changes` | ✅ |
| `git diff --check` | ✅ |
| Coverage report upload | ✅ |
| .NET analyzers (дополнительные) | ✅ |
| Dependency vulnerability scan | ✅ |
| Smoke test архивов | ✅ |
| Linux ARM64 + macOS x64 | ✅ |
| SBOM | ✅ |
| Установщики MSIX + `.deb` (`packaging.yml`) | ✅ |
| Сверка чисел в документации с деревом (`verify-docs.ps1`) | ✅ |
| Подпись артефактов (cosign, `packaging/cosign.pub`) | ✅ |
| Авто-changelog | ✅ |

### GitLab CI/CD

| Задача | Статус |
|---|---|
| Build + test + coverage | ✅ |
| `dotnet format --verify-no-changes` | ✅ |
| `git diff --check` | ✅ |
| Сверка тега с версией | ✅ |
| Publish 5 платформ (win-x64, linux-x64/arm64, osx-arm64/x64) + sha256 | ✅ |
| Подпись архивов cosign + `.sigstore.json` в релизе | ✅ |
| GitLab Release с changelog из git (`release_notes.md` → `description`) | ✅ |

Заметка: `release-cli` читает описание релиза из файла, если значение `description` не содержит пробелов (`description: "./release_notes.md"`). Файл генерирует job `release_notes` из `git log <предыдущий тег>..<тег>`; для полной истории и тегов ему задан `GIT_DEPTH: "0"`.

### GitFlic CI/CD

| Задача | Статус |
|---|---|
| Конфигурация `gitflic-ci.yaml` | ✅ verify на push, publish и release на тег `v*` |
| Build + test + coverage gate 85% | ⏳ конфиг готов, запуск не выполнялся |
| Сверка тега с версией | ✅ в job `test` |
| Publish 5 платформ + sha256 | ⏳ пять задач stage `publish`, артефакты через `needs` |
| Подпись архивов cosign + `.sigstore.json` в артефактах | ⏳ шаги добавлены, запуск не выполнялся |
| Создание релиза и загрузка вложений | ⏳ job `release` через REST API GitFlic |

Заметки по платформе: конфигурация читается из `gitflic-ci.yaml` в корне репозитория.
Ключевых слов `default` и `interruptible` в GitFlic нет, поэтому `image` и `cache`
перечислены в каждой задаче. `needs` — плоский массив имён задач, артефакты указанных
задач подтягиваются автоматически; объектной формы `{job, artifacts}` нет. Из
предопределённых переменных отсутствуют `CI_COMMIT_REF_SLUG` (поэтому ключ кэша
фиксированный — `nuget`) и `GIT_DEPTH` (историю и теги для changelog job `release_notes`
добирает `git fetch --tags --unshallow`). Релиз создаётся вызовом
`POST /project/{owner}/{project}/release`, а архивы доливаются multipart-ом
`POST .../release/{uuid}/file` с заголовком `Authorization: token $CI_JOB_TOKEN`:
ключевое слово `release` требует образ `gcli` и умеет только `name`/`description`/`tag_name`
без вложений. Задачи рассчитаны на docker-тип (образ `mcr.microsoft.com/dotnet/sdk:10.0`).

Удаление запусков из истории: GitHub — `DELETE /actions/runs/{id}` (есть в API); GitLab —
`DELETE /projects/:id/pipelines/:id` (есть в API); SourceCraft — CI-run endpoints не
доступны в публичном API; GitFlic — раздел `cicd` публичного API описывает жизненный цикл
конвейеров и задач, но удаление запуска в нём не заявлено. Во всех платформах операции
через API требуют права администратора/мэйнтенера.

### SourceCraft CI/CD

| Задача | Статус |
|---|---|
| Конфигурация `.sourcecraft/ci.yaml` | ✅ verify на push в master и pull request; publish на тег `v*` |
| Build + test + coverage gate 85% | ✅ run 26 зелёный (5 кубиков, artifact `coverage/`) |
| Сверка тега с версией | ✅ в workflow `publish` |
| Publish трёх платформ + sha256 как артефакты | ✅ run 36 на теге `v0.5.2`: `build-all` + `publish-release` зелёные |
| Выгрузка артефактов в release через API | ✅ `publish-release` постит в `api.sourcecraft.tech/.../releases` и грузит вложения |

Важно про формат: `settings` (в т.ч. `max_cube_duration`) допустим только на уровне
workflow — блок `settings` внутри кубика валит весь файл с `error while parsing yaml
file` без подробностей. Имя workflow `release` лучше не использовать (коллизия с
встроенным понятием релиза), для публикации — `publish`. Многострочный `script`
выполняется через `sh` (dash), где `set -o pipefail` не поддерживается и валит шаг с
`Illegal option -o pipefail` — для публикации достаточно `set -eu`.

---

## Архитектурный план

### Текущая структура

```
src/OllamaAgent.App/
  Program.cs                       ← 24 строки
  App.axaml(.cs)                   ← 26 + 27 строк
  AgentOrchestrator.cs             ← 275 строк
  OllamaClient.cs                  ← 165 строк
  OllamaStreamingParser.cs         ← 164 строки
  MarkdownRenderer.cs              ← 16 строк
  Domain/
    AgentTools.cs                  ← 306 строк, реестр 24 инструментов + плагины (`IToolPlugin`)
    GitCommandPolicy.cs            ← 269
    ShellArgumentParser.cs         ← 170
    ToolApprovalRules.cs           ← 149
    ProjectScanner.cs              ← 129
    BuildTools.cs                  ← 114
    Models.cs                      ← 98
    ConversationStore.cs           ← 210
    ExecutableLocator.cs           ← 74
    FileSystemTools.cs             ← 73
    ToolPolicy.cs                  ← 73
    PathGuard.cs                   ← 79
    ProcessRunner.cs               ← 59
    ToolOutputLimiter.cs           ← 47
    ToolPathPolicy.cs              ← 19
    AgentSettings.cs               ← 102, SchemaVersion + миграции
    Project.cs                     ← 97
    WorkflowJournal.cs             ← 96
    Constants.cs                   ← 53
    SessionState.cs                ← 45, состояние рабочего места (`SessionStore`)
    IToolPlugin.cs                 ← 23, API расширений инструментов
    OllamaAddress.cs, ConversationNaming.cs, AtomicFileStore.cs
    ChatHistoryActions.cs, AppPaths.cs, PlanApproval.cs, ProductInfo.cs,
    KeyboardShortcuts.cs, IOllamaClient.cs
  Application/
    AgentRuntimeFactory.cs         ← 32 строки
    AgentRuntime.cs                ← 25 строк
    IUiInteraction.cs              ← 46 строк
  Infrastructure/
    IdleTimeoutStream.cs           ← 70 строк
    AppLogger.cs                   ← 45 строк
    HttpClientProvider.cs          ← 28 строк
  UI/
    MainWindow.axaml(.cs)          ← 237 + 124 строки, тонкий слой над MainViewModel
    DialogWindows.cs               ← 138 строк, композиция модальных окон
    SettingsWindow.cs              ← 165 строк
    ProjectWindow.cs               ← 51 строка
    ViewModels/
      MainViewModel.cs             ← 337 строк (+ partial-файлы .Agent/.Conversations/.Projects/.Workflow)
      ConversationViewModel.cs     ← 37 строк
      MessageViewModel.cs          ← 61
      ToolCardViewModel.cs         ← 86
      StreamingMessageViewModel.cs ← 15
      ToolOptionViewModel.cs       ← 22
      WorkflowItemViewModel.cs     ← 11
```

> Менеджеры `MessageManager`, `ConversationManager`, `ProjectManager`, `ModelManager`,
> `RunManager` удалены на этапе 0 как неиспользуемые дубли логики `MainWindow`.
> Легаси-копии `icon.ico` / `icon.png` в корне проекта не используются (иконка берётся из `Assets/`).
> На этапе F удалён мёртвый `OllamaOptions`; императивные диалоги `MainWindow` вынесены в
> `DialogWindows.cs`; `ToolArgumentParser.argument` задокументирован как legacy-совместимость (срок жизни — 3.4).

### Целевая структура

```
src/OllamaAgent.App/
  Program.cs
  App.axaml(.cs)
  MainWindow.axaml(.cs)          ← ~100 строк, только навигация и привязки
  UI/
    ViewModels/
      MainViewModel.cs
      ConversationViewModel.cs
      ProjectViewModel.cs
      SettingsViewModel.cs
    Controls/
      MarkdownMessageControl.cs
  Application/
    AgentRuntimeFactory.cs
    AgentRuntime.cs
  Domain/
    ChatMessage.cs, Models.cs, Constants.cs, AppPaths.cs, PlanApproval.cs, ChatHistoryActions.cs
    AgentSettings.cs
    ConversationStore.cs
    WorkflowJournal.cs
    Project.cs
    ToolPolicy.cs
  Tools/
    IToolRegistry.cs
    FileSystemTools.cs
    ProcessTools.cs
    GitTools.cs
    WebSearchTools.cs
    BuildTools.cs
  Infrastructure/
    HttpClientProvider.cs
    AppLogger.cs
    OllamaClient.cs
    OllamaStreamingParser.cs
```

### Рекомендуемые интерфейсы

- `IOllamaClient` — ✅ (уже есть)
- `IProcessRunner` — ✅ (внедряется через `AddAgentServices`)
- `IFileSystemService` — ✅ (внедряется через `AddAgentServices`)
- `IWebSearchClient` — ❌ (нет, `WebSearchTools`)
- `IToolRegistry` — ❌ (нет, статический словарь)
- `IToolApprovalPrompt` — ✅ (внедряется через `AddAgentServices`)
- `IUpdateChecker` — ✅ (внедряется через `AddAgentServices`, проверка GitHub Releases при старте)
- `ISettingsStore` — ❌ (нет, `AgentSettings` + `File`)
- `IConversationStore` — ❌ (нет, `ConversationStore` — статика)

### Рекомендуемые пакеты

- `CommunityToolkit.Mvvm` — MVVM-макро для `INotifyPropertyChanged`, `ObservableObject`, `RelayCommand`.
- `Microsoft.Extensions.DependencyInjection` — DI-контейнер.
- `Avalonia.Headless.XUnit` — headless-рендеринг для acceptance-тестов.

---

## История релизов

| Версия | Дата | Ключевые изменения |
|---|---|---|
| v0.1.x | — | MVP: чат, streaming, базовые tools |
| v0.2.0 | — | ToolPolicy, ToolApproval, политика безопасности |
| v0.3.0 | — | Проекты, диалоги (CRUD), экспорт/импорт, workflow-журнал |
| v0.3.1 | — | Shell исключён из command/terminal/git; Always allow по операции |
| v0.3.2 | — | Ограниченное окно истории с суммаризацией, ConversationDocument v2 |
| v0.4.0 | — | Типизированные схемы инструментов, AgentRuntime, NDJSON-логи, CI-вордгаты |
| v0.4.1 | — | Git-allowlist, запрет опасных флагов, toolchain/build allowlist |
| v0.5.0 | — | Декомпозиция `AgentTools` (1333 → 267 строк, 8 классов в `Domain/`), `IdleTimeoutStream` для пауз в стриме, coverage-gate 85% по домену в CI |
| v0.5.1 | — | Разбивка `AgentTests.cs` на 22 зонных файла + `TestHelpers.cs` (пункт 2.3), CI/CD на SourceCraft (`.sourcecraft/ci.yaml`: verify с coverage-gate, publish по тегу). Поведение продукта не менялось: 311 тестов, покрытие 91.94% |
| v0.5.2 | — | Этап A: `.codeassistant/` в игноре, устойчивые `ProjectStore`/`AgentSettings`, общий `AtomicFileStore`, `project_analyzer` терпит дубликаты свойств, UI-логирование ошибок |
| v0.5.3 | — | Этап B: изоляция запуска по версии/агенту, закрытие окна с отменой run, запрет retry стриминга после выдачи контента, `ConversationNaming` для имён диалогов, исправлен битый `appicon.ico` |
| v0.5.4 | — | Этап C (3.1b): `MainWindow` на data binding (`ItemsControl` + типизированные `DataTemplate`), команды и привязки вместо обработчиков, `MainViewModel`/item-VM, code-behind 956 → 247 строк |
| v0.6.0 | — | Этап D (4.3–4.5): `AgentSettings` `SchemaVersion` + миграции v1→v2; восстановление сессии (`SessionState`/`SessionStore`, активный проект/диалог/скролл); стабильный API плагинов `IToolPlugin` в `AgentTools` |
| v0.6.1 | — | Этап E (настройка Ollama-сервера): `OllamaAddress` — единая нормализация и отображение адреса; `Validate` сообщает причину отказа вместо молчаливого localhost; диалог опрашивает введённый адрес и не блокирует сохранение при недоступном сервере; настройки применяются без перезапуска; панель показывает реальный адрес |

---

## Связанные файлы

- `README.md` — документация пользователя.
- `CHANGELOG.md` — история релизов из conventional commits (релизные заметки платформ строятся из того же диапазона тегов).
- `Directory.Build.props` — единый источник версии.
- `.github/workflows/` — GitHub Actions (build, test, release, packaging).
- `.gitlab-ci.yml` — GitLab CI/CD.

---

*Этап 0 закрыт, поэтому новые инструменты добавляются на общих основаниях — но только вместе с тестами: порогом входа остаются гейты (формат, whitespace, Release-сборка без предупреждений, 848 unit- и 8 acceptance-тестов, coverage-gate 85%).*
