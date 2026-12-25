# Ollama Agent

Кроссплатформенный desktop-агент на C#/.NET и Avalonia для локальных моделей Ollama.

## Возможности

- Чат с Ollama через `http://localhost:11434/api/chat`.
- Потоковый вывод ответа в UI с индикатором количества токенов и скорости генерации.
- Параметры генерации (`temperature`, `top_p`, `num_ctx`, `num_predict`, `seed`), `keep_alive` и собственный системный промпт в настройках: валидация, подсказки и сброс к дефолтам; `num_ctx` изменяет размер контекста.
- Информация о выбранной модели (`/api/show`: контекст, квантование, возможности `vision`/`tools`), список загруженных моделей (`/api/ps`: размер, VRAM, время до выгрузки) и кнопка выгрузки модели (`keep_alive: 0`).
- Мультимодальность: прикрепление изображений для vision-моделей и текстовых файлов; вложения встраиваются в сообщение с маркером `<attachment>` и лимитами на число и размер, отображаются в карточке сообщения.
- Индикатор `prompt tokens / num_ctx` в статусе запуска и предупреждение при заполнении контекста на 85%; суммаризация отброшенной истории упоминает использованные инструменты.
- Полная история диалога сохраняется; для запроса к модели строится ограниченное окно с кратким содержанием предыдущих сообщений.
- Диалоги хранят заголовок, даты создания и обновления, идентификатор проекта и версию схемы; экспорт и импорт сохраняют эти метаданные.
- Рабочее место восстанавливается при запуске: активный проект, открытый диалог и позиция прокрутки сохраняются в `session.json` и возвращаются на место.
- `AgentSettings` версионируется (`SchemaVersion`) и миграции применяются при чтении, поэтому старые файлы настроек продолжают работать.
- Инструменты используют типизированные JSON-схемы; карточки вызовов восстанавливаются из истории, а повтор шага продолжает диалог с моделью.
- Workflow-журнал загружается при старте и хранит терминальные записи о выполнении инструментов.
- Структурное NDJSON-логирование в `app.ndjson`: запуск агента, состояния, вызовы инструментов, ошибки и метрики.
- Composition root `AgentRuntimeFactory` создаёт `HttpClient`, `OllamaClient`, `AgentTools` и `AgentOrchestrator` для текущего проекта и освобождает ресурсы при переключении проекта и закрытии окна.
- Расширенный Markdown: заголовки, списки, таблицы, код и HTML-представление через Markdig.
- LaTeX сохраняется в сообщениях в формате `$...$` и `$$...$$` для отображения math-рендерером UI.
- Копирование любого сообщения и выделяемый текст ответа.
- Инструменты: файловая система, bounded read-only project analyzer с анализом `.csproj`, approval-gated запуск `dotnet test` для выбранного проекта и поиск по локальной документации, процессы, shell/терминал, компиляторы и build-утилиты, Git/GitHub с разделением read-only и write-операций, preview команды перед approval, видимый workflow-журнал с раскрытием полного результата, а также DuckDuckGo web search.
- Windows (`cmd.exe`) и Linux/macOS (`/bin/sh`) определяются автоматически.

## Запуск

1. Установите Ollama и загрузите модель, например `ollama pull llama3.2`.
2. Запустите `dotnet run --project src/OllamaAgent.App`.

Проверка: `dotnet test OllamaAgent.slnx`.

Покрытие снимается только с настройками коллектора:

```bash
dotnet test OllamaAgent.slnx --configuration Release \
  --collect:"XPlat Code Coverage" --settings coverlet.runsettings --results-directory coverage
dotnet run tools/coverage-gate.cs -- coverage 85
```

Без `--settings coverlet.runsettings` отчёт не создаётся: Cobertura падает на управляющих символах в именах сгенерированных XAML-методов.

## Архитектура и качество

- Слои: `Infrastructure` (`AppLogger`, `HttpClientProvider`), `Application` (`AgentRuntime`, `AgentRuntimeFactory`), доменные сервисы (`OllamaClient`, `AgentTools`, `AgentOrchestrator`, `ConversationStore`, `SessionStore`) и Avalonia UI.
- Инструменты расширяются через `IToolPlugin`: плагин объявляет схемы и выполняет свои инструменты, а `AgentTools` применяет к ним ту же политику (`EnabledTools`, approval); встроенные инструменты не перекрываются.
- UI построен на MVVM: `MainWindow` — тонкий слой над `MainViewModel`, сообщения и карточки инструментов рендерятся через привязанные `ItemsControl` с типизированными `DataTemplate`; оконные операции (диалоги, файловые пикеры, подтверждения) вынесены в `IUiInteraction`, а привязки скомпилированы (`x:CompileBindings`).
- Версия продукта задаётся один раз в `Directory.Build.props` и синхронизируется с тегом релиза в CI.
- `EnableNETAnalyzers`, `AnalysisLevel=latest` и `TreatWarningsAsErrors=true` включены для всех проектов.
- В CI проверяются форматирование (`dotnet format --verify-no-changes`), сборка без предупреждений, тесты и покрытие (`XPlat Code Coverage`).
- Пути приложения централизованы в `AppPaths`: настройки, проекты, логи и workflow-журналы.

## Установка

- Готовые установщики публикуются в [GitHub Releases](https://github.com/adrobotov/OllamaAgent.App/releases):
  - `OllamaAgent-<version>-win-x64.msix` — Windows 10 1809 и новее. Пакет не подписан: `Add-AppxPackage`
    принимает его с `-AllowUnsigned` либо на машине с включённым режимом разработчика.
  - `ollama-agent_<version>_amd64.deb` — Debian/Ubuntu: `sudo apt install ./ollama-agent_<version>_amd64.deb`,
    запуск через меню или командой `ollama-agent`.
- Рядом с каждым файлом публикуется контрольная сумма SHA-256 (`.sha256` или `SHA256SUMS.txt`),
  а сами архивы подписаны cosign: рядом лежит `<архив>.sigstore.json`. Порядок проверки — в
  `docs/SIGNING.md`.
- portable-архивы (без установщика) — см. раздел «Сборка и релиз» ниже.

## Сборка и релиз

- Готовые релизы: [GitHub Releases](https://github.com/adrobotov/OllamaAgent.App/releases), [MosHub Releases (hub.mos.ru)](https://hub.mos.ru/avdrobotov/ollamaagent-app/-/releases), [SourceCraft Releases (sourcecraft.dev)](https://sourcecraft.dev/alexdrobotov/ollamaagent-app/releases), [GitFlic Releases (gitflic.ru)](https://gitflic.ru/project/alexdrobotov/ollamaagent-app/releases) и [GitVerse Releases (gitverse.ru)](https://gitverse.ru/adrobotov/ollamaagent-app/releases).
- `Build` и `Test` запускаются GitHub Actions для push в `master` и pull request.
- Релиз создаётся автоматически при отправке тега вида `v0.6.0`; CI проверяет, что тег совпадает с версией в `Directory.Build.props`.
- Релиз содержит self-contained архивы для Windows x64, Linux x64/ARM64 и macOS ARM64/x64 вместе с контрольными суммами SHA-256 (`SHA256SUMS.txt` в GitVerse, `.sha256` рядом с архивом на остальных платформах) и подписями cosign (`<архив>.sigstore.json`). Публичный ключ — `packaging/cosign.pub`.
- Для GitLab CI/CD на `hub.mos.ru` используется `.gitlab-ci.yml`: push и merge request запускают формат-проверку и тесты с покрытием, а тег `v*` собирает пять платформ (Windows x64, Linux x64/ARM64, macOS ARM64/x64), публикует архивы и контрольные суммы в Package Registry и создаёт GitLab Release с changelog из истории коммитов.
- Для GitFlic CI/CD используется `gitflic-ci.yaml`: push в ветку запускает формат-проверку и тесты с покрытием (coverage gate 85%), тег `v*` собирает пять платформ (Windows x64, Linux x64/ARM64, macOS ARM64/x64) с контрольными суммами и подписями, генерирует changelog из истории коммитов и создаёт релиз с загруженными архивами через REST API GitFlic.
- Для GitVerse используется `.gitverse/workflows/release.yml`: тег `v*` проверяет версию, собирает пять платформ в одном job (лимит облачного раннера — 30 минут, кеша и Docker нет), публикует архивы и `SHA256SUMS.txt` через Public API платформы. Требуется секрет `RELEASE_API_KEY` с правом записи в репозиторий; настройка описана в `docs/CI-SETUP.md`.

## Логи

Приложение пишет NDJSON-лог в `%APPDATA%\OllamaAgent\logs\app.ndjson` (Windows) или `~/.config/OllamaAgent/logs/app.ndjson` (Linux/macOS). Каждая строка содержит `timestamp`, `level`, `category`, `message` и, для ошибок, `exception`. Аргументы инструментов и их вывод в лог не попадают.

## Безопасность

Безопасный режим инструментов включён по умолчанию: доступ к каталогам ограничен рабочим проектом, команды проходят allowlist, сетевой доступ отключён, а опасные операции требуют подтверждения.

- Команды запускаются напрямую через `ProcessStartInfo.ArgumentList` без shell; операторы оболочки (`&`, `;`, `|`, `$`, `<`, `>`) и переводы строк отклоняются.
- Список разрешённых команд по умолчанию пуст; `command` и `terminal` не смогут запускать произвольные исполняемые файлы, пока allowlist не настроен.
- Запись файлов (`file_write`, `filesystem_write`) и запуск `command`, `terminal`, `build`, `project_test` требуют подтверждения.
- `Always allow` привязывается к операции: подкоманде git (`git push`, `git reset`) или исполняемому файлу (`command dotnet`), а не ко всему инструменту.
- `Always allow` не сохраняется для высокорисковых операций: `command`, `terminal`, `build`, `project_test` и write-подкоманд git — они подтверждаются каждый раз.
- Git-подкоманды ограничены allowlist; hooks отключены через `core.hooksPath`, алиасы и внешние команды блокируются.
- Для git запрещены опции, способные выполнить внешние программы (`-c`, `--config-env`, `--exec-path`, `--upload-pack`, `--receive-pack`, `--exec`, `--ext-diff`, `--textconv`), а `-C`, `--git-dir` и `--work-tree` проверяются на выход за разрешённые каталоги.
- `git diff`, `git show` и `git log` запускаются с `--no-ext-diff` и `--no-textconv`, чтобы не вызывать внешние diff-драйверы.
- `toolchain` и `build` принимают только известные компиляторы и build-утилиты; произвольные исполняемые файлы и пути отклоняются.
- `project_analyzer` и `project_docs_search` не переходят по символическим ссылкам, чтобы не читать файлы вне разрешённого каталога.
- `web_search` работает только при явно включённом сетевом доступе в настройках.

В настройках можно явно включить режим разработчика (`unrestricted tools`), который снимает часть этих ограничений; используйте его только для доверенных локальных сценариев. Инструменты всё равно выполняются с правами текущего пользователя и не являются sandbox.
