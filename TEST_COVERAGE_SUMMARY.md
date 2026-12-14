# Test Coverage Summary

Актуальные числа на v0.8.1 (проверено `dotnet test` + `tools/coverage-gate.cs`).

## Гейты

| Проверка | Результат |
|---|---|
| Unit-тесты (`tests/OllamaAgent.Tests`) | 805 зелёных |
| Acceptance-тесты (`tests/OllamaAgent.Acceptance`) | 8 зелёных |
| Покрытие домена (coverage-gate 85%) | 92.56% — 3944 из 4261 строк |
| Исключено из гейта (Avalonia-слой) | 1086 строк, 11 типов |
| Release build | 0 ошибок, 0 предупреждений |
| Release build офлайн (индекс уязвимостей недоступен) | 0 ошибок, 0 предупреждений: `NU1900` подавлен в `Directory.Build.props` |
| `tools/verify-docs.ps1` | 0 — числа и коммит в документации совпадают с деревом |
| Уязвимые пакеты | нет |

## Запуск с покрытием

Покрытие снимается **только** с настройками `coverlet.runsettings`:

```powershell
dotnet test OllamaAgent.slnx --configuration Release `
  --collect:"XPlat Code Coverage" `
  --settings coverlet.runsettings `
  --results-directory coverage

dotnet run tools/coverage-gate.cs -- coverage 85
```

Без `--settings coverlet.runsettings` сбор отчёта падает: скомпилированный XAML
содержит управляющие символы в имени сгенерированного метода, и Cobertura пишет
`'\u0001', hexadecimal value 0x01, is an invalid character`. `coverage.cobertura.xml`
не появляется, гейт по пустому каталогу завершается ошибкой.

Вспомогательные отчёты:

```powershell
pwsh -NoProfile -File tools/coverage-report.ps1      # таблица по классам
pwsh -NoProfile -File tools/uncovered-detail.ps1     # непокрытые строки
```

## Слабые места гейта

Типы с наименьшим покрытием среди учитываемых (`>=10` строк):

| Тип | Покрытие | Строк |
|---|---|---|
| `CompiledAvaloniaXaml.!AvaloniaResources` | 0.0% | 57 |
| `SdkMcpClientFactory` | 64.1% | 131 |
| `RegexGenerator_g…__Utilities` | 66.7% | 15 |
| `AppPaths` | 69.2% | 13 |
| `AgentRuntime` | 85.7% | 14 |

Первые и третий — сгенерированные XAML и `RegexSourceGenerator` типы: их строки исполняются из
сгенерированного кода, а не из исходника, поэтому нули и дробные проценты там ожидаемы.

Гейт объединяет отчёты обоих тестовых проектов по номеру строки, а не берёт один файл: строка
считается покрытой, если её выполнил любой из проектов. Без этого результат зависел бы от того,
какой отчёт записался последним, — отчёт только acceptance-проекта давал 34% на зелёной ветке.

`SdkMcpClientFactory` — тонкая обёртка над SDK: она строит транспорты и маппит результаты, а сами
подключения проверяются интеграционно. Чистые решения (какие опции транспорта строятся, какие переменные
окружения наследуются, как разрешаются `${ENV}`) вынесены в `BuildStdioOptions`/`BuildHttpOptions` и покрыты
`McpRemoteTransportTests`.

`ServiceCollectionExtensions` (DI composition root) покрыт `ServiceCollectionExtensionsTests`.

## Исключения из гейта

`tools/coverage-gate.cs` исключает Avalonia-слой и точки входа: `MainWindow`,
`SettingsWindow`, `ProjectWindow`, `App`, `Program`, `MainViewModel`, окна диалогов.
Причина в комментарии гейта: они управляют окнами и диалогами через `IUiInteraction`
и требуют Avalonia-хоста. Поведение этих классов покрывают acceptance-тесты на
`Avalonia.Headless`; чистые item-модели (`MessageViewModel`, `ToolCardViewModel`, …)
остаются в гейте и покрыты unit-тестами.

## История

Кампания по повышению покрытия (домен 65.4% → 72.73%) добавила
`DomainCoverageTests.cs` и `ViewModelCoverageTests.cs`: обработка ошибок и кодировок в
`ConversationStore`/`ProjectStore`/`SessionStore`/`AgentSettings`, `ProcessRunner`
(отказ от batch-скриптов), `FileSystemTools`, `GitCommandPolicy`, `DocumentationIndex`,
`WorkflowJournal`, `AtomicFileStore`, item-модели и `SettingsViewModel`. Шаги запуска из
той кампании устарели; актуальные команды — выше.
