# Test Coverage Summary

Актуальные числа на HEAD `99b251a` (проверено `dotnet test` + `tools/coverage-gate.cs`).

## Гейты

| Проверка | Результат |
|---|---|
| Unit-тесты (`tests/OllamaAgent.Tests`) | 601 зелёный |
| Acceptance-тесты (`tests/OllamaAgent.Acceptance`) | 7 зелёных |
| Покрытие домена (coverage-gate 85%) | 95.59% — 4424 из 4628 строк |
| Исключено из гейта (Avalonia-слой) | 1592 строки, 11 типов |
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
| `AgentRuntime` | 85.7% | 28 |
| `AtomicFileStore` | 86.7% | 30 |
| `ToolCardViewModel` | 87.0% | 92 |
| `ProjectStore` | 87.2% | 78 |
| `SessionStore` | 87.5% | 32 |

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
