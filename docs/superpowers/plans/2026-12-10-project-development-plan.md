# План реализации: развитие и исправление Ollama Agent

> **Для агентов:** ОБЯЗАТЕЛЬНЫЙ ПОДНАВЫК: используй superpowers:subagent-driven-development (рекомендуется) или superpowers:executing-plans, чтобы выполнить этот план задача за задачей. Шаги отмечай флажками (`- [ ]`).

**Цель:** довести Ollama Agent до релиза v1.0 — продуктовый дистрибутив, непротиворечивая документация и ложные срабатывания гейта в офлайн-среде.

**Архитектура:** три независимых направления. (1) Продукт: установщик, автообновление, локализация — это код и скрипты, которые дают пользователю способ установить и обновить приложение без чтения README. (2) Качество: гейт покрытия ограничен сборкой `--no-build` и артефактами CI, а документация приводится к факту прогоном скрипта сверки. (3) Процесс: гигиена веток и обновление `Directory.Build.props`. Слои проекта не меняются: домен остаётся внедряемым через `AgentRuntimeFactory` и `AddAgentServices`.

**Стек:** C#/.NET 10, Avalonia 12.2, xUnit v3, `dotnet` CLI, GitHub Actions (MSIX), GitLab CI, Avalonia `ResourceDictionary` для локализации, Sigstore/cosign для подписи (опционально, по решению инфраструктуры).

**Спецификация:** этот документ — единственная спецификация. Раздел «Фактическое состояние» — источник чисел; каждый шаг, который правит документ, обязан сверяться с ним.

## Фактическое состояние (проверено на `d806faf`)

| Проверка | Факт |
|---|---|
| `dotnet test` гейты | 580 unit + 7 acceptance, зелёные (7 `[AvaloniaFact]` в `AcceptanceScenario.cs`) |
| coverage-gate | 95.59%, 4424 из 4628 строк, исключено 1592 строки (11 типов) |
| Размер `src` | 5527 строк: `Domain/` 2846, `UI/` 1719, инфраструктура/Application 962 |
| Файлы > 400 строк | нет ни в `src`, ни в `tests` |
| `MainWindow.axaml.cs` | 151 строка, `ServiceProvider` диспозится в `OnClosing` (`finally`) |
| `ServiceCollectionExtensionsTests` | существует |
| Ветки `test` на ремоутах | отсутствует |
| README про `coverlet.runsettings` | есть (строки 33–38) |
| `ROADMAP.md` | 461 строка: смешаны устаревшие ❌ и свежие ✅ по одним и тем же пунктам, HEAD `69cc6af`, 571 тест |
| `TEST_COVERAGE_SUMMARY.md` | 571 тест, HEAD `69cc6af` |
| `docs/SIGNING.md` | «Current State (v0.7.0)» |
| `docs/CI-SETUP.md` | 99 строк, нет GitVerse-эндпоинтов и GitFlic-агента |
| Упаковка | нет: ни `.iss`, ни `.wxs`, ни `.deb`, ни `.dmg`, ни `.appx` |
| Автообновление | нет |
| `csproj` | без `ApplicationIcon` |
| Литералы UI | смешаны: русские в XAML, английский `LOCAL AI WORKSPACE` в `MainWindow.axaml:142` |
| Офлайн-сборка | `TreatWarningsAsErrors` + `NU1900` из недоступного `api.nuget.org` = **build failure**, не предупреждение |
| Лицензия | `LICENSE` отсутствует |
| GitFlic | конвейеры #20, #23 висят `PENDING`, агент не подключён |

## Глобальные ограничения

- `TreatWarningsAsErrors=true`, `AnalysisLevel=latest` для всех проектов: любой новый код собирается с 0 предупреждений.
- Файл — не больше 400 строк; `Domain/` — обязательный критерий.
- Комментарии в коде — по языку окружающего файла; `.props`, `.yml`, `.cs` — английский, документы — русский.
- Покрытие снимается только с `--settings coverlet.runsettings`.
- Команды, изменяющие репозиторий (tag, push, force), выполняются только по явному подтверждению.
- Агентские инструменты (`command`, `git_push`) остаются approval-gated; новые возможности их не обходят.

## Что на самом деле осталось исправить

- Пункты ROADMAP 154–159 (N1–N6) **закрыты в коде**: `ServiceProvider` диспозится, тесты `ServiceCollectionExtensions` есть, README документирует `coverlet.runsettings`, ветки `test` нет. Осталось привести `ROADMAP.md` в соответствие (задачи 1–2).
- `NU1900` — **реальный дефект** сборочного контура: офлайн-разработчик не может собрать проект (задача 4).
- `docs/SIGNING.md`, `docs/CI-SETUP.md`, `TEST_COVERAGE_SUMMARY.md` описывают прошлое (задачи 2–3).
- Самое большое расстояние до «пользователь может поставить и обновить приложение» — отсутствие установщиков и автообновления (задачи 5–6). Это главный продуктовый пробел.

## На что смотреть при проверке

- **Сборка офлайн / без NuGet** — пользователь с включённым офлайн-режимом получает `error NU1900` вместо сборки; ожидание — сборка проходит, аудит отдельным шагом.
- **Пользователь без сети при старте** — автообновление не должно вешать запуск или падать с ошибкой; ожидание — тихий пропуск проверки.
- **Пользователь без прав администратора на Windows** — установка `.msix` user-scope не требует UAC; ожидание — установка без повышения прав.
- **Пользователь с нестандартным DPI / тёмной темой** — ресурсы локализации и иконка не ломают разметку; ожидание — подписи влезают в те же контейнеры.
- **Пользователь, у которого GitFlic недоступен** — README и CI-документация не обещают там релиз, которого нет; ожидание — честная пометка «агентом обслуживается вне репозитория».

---

## Структура файлов

| Файл | Ответственность |
|---|---|
| `ROADMAP.md` | единственный источник статуса этапов; раздел «Долги» удаляется, статусы — из факта |
| `TEST_COVERAGE_SUMMARY.md` | числа покрытия, синхронизированные скриптом |
| `docs/SIGNING.md` | политика подписи; версия текущего состояния |
| `docs/CI-SETUP.md` | настройка CI на шести платформах: эндпоинты, заголовки, секреты, агенты |
| `tools/verify-docs.ps1` | сверка чисел в `docs`/`TEST_COVERAGE_SUMMARY.md` с `Directory.Build.props` и результатом тестов; exit 1 при расхождении |
| `Directory.Build.props` | `NuGetAuditMode`/`NuGetAudit` — офлайн-сборка |
| `tests/OllamaAgent.Tests/OfflineBuildDocsTests.cs` или расширение `ToolSeamTests` | закрепление лимитов `Constants` |
| `packaging/linux/ollama-agent.desktop` | Linux-запуск |
| `packaging/windows/AppxManifest.xml` | MSIX-манифест |
| `.github/workflows/packaging.yml` | сборка MSIX на теге |
| `src/OllamaAgent.App/Domain/UpdateChecker.cs` + `IUpdateChecker` | проверка новой версии по HTTP |
| `src/OllamaAgent.App/UI/Resources/Strings.ru.axaml` (и `.en.axaml`) | локализация UI |
| `src/OllamaAgent.App/OllamaAgent.App.csproj` | `ApplicationIcon` |

---

## Задача 1: привести `ROADMAP.md` к фактическому состоянию

**Файлы:**
- Изменить: `ROADMAP.md` (строки 5–7, 32–34, 60–70, 154–159, 259–277, 350–378, 527–533)
- Тест: `tools/verify-docs.ps1` (создаётся в задаче 4; здесь — только подготовка данных)

**Интерфейсы:**
- Использует: факты из таблицы «Фактическое состояние» выше.
- Даёт: в `ROADMAP.md` нет строки `⏳ Авто-changelog` и `⏳ DI`; нет строк 154–159 как «известных проблем»; в таблицах 5.x статусы совпадают с фактом.

- [ ] **Шаг 1:** заменить строку 5 на `Текущая версия: **v0.7.1**`, строку 7 — на `Проверено на HEAD d806faf: 580 unit- и 7 acceptance-тестов, покрытие домена 95.59%, уязвимых пакетов нет.`
- [ ] **Шаг 2:** удалить строки 32–34 (`⏳ Авто-changelog`, `⏳ DI`, `⏳ Подпись`) из блока Sprint 2, потому что 19–20 и 66–67 объявляют их закрытыми; подпись остаётся единственной отложенной и переносится строкой в раздел «Долги».
- [ ] **Шаг 3:** удалить раздел «известных проблем» (строки 154–159): каждое из N1–N4, N6 закрыто в коде, а N5 (подпись) переносится в новый раздел `## Долги` с одной строкой `⏳ Подпись артефактов — policy в docs/SIGNING.md, реализация по решению инфраструктуры`.
- [ ] **Шаг 4:** привести таблицу 5.x (259–277) к статусу из факта: 4.1 ✅ v0.7.0, 4.2 ✅ v0.7.0, 5.1 ✅ v0.7.0, 5.2 ✅ Sprint 2, 5.3 ✅ Sprint 2, 5.4 ✅ Sprint 2, 5.6 ✅ Sprint 3, 5.7 ✅ Sprint 2, 5.5 ⏳.
- [ ] **Шаг 5:** в таблице «интерфейсы» (527–533) убрать ❌ у `IProcessRunner`, `IFileSystemService`, `IToolRegistry`, `ISettingsStore`, `IConversationStore`, потому что они внедряются через `AddAgentServices`; не делать этого для `IWebSearchClient` без проверки в задаче 2.
- [ ] **Шаг 6:** сверить `git log` и маркеры: в файле не осталось `69cc6af`.
- [ ] **Шаг 7:** закоммитить.

```powershell
git add ROADMAP.md
git commit -m "docs(roadmap): resync status with the shipped v0.7.1 tree"
```

## Задача 2: закрыть оставшиеся пробелы состояния документации

**Файлы:**
- Изменить: `TEST_COVERAGE_SUMMARY.md:3,9`
- Изменить: `docs/SIGNING.md:3`
- Проверить и, при расхождении, поправить: `ROADMAP.md` (интерфейсы 527–533)

**Интерфейсы:**
- Использует: числа из «Фактическое состояние».
- Даёт: эти документы не содержат `69cc6af` и `571`.

- [ ] **Шаг 1:** заменить `69cc6af` на `d806faf` и `571` на `580` в `TEST_COVERAGE_SUMMARY.md:3,9`.
- [ ] **Шаг 2:** в `docs/SIGNING.md:3` заменить `Current State (v0.7.0)` на `Current State (v0.7.1)` и добавить в список checksums GitVerse (уже есть) без изменений.
- [ ] **Шаг 3:** поиск `IWebSearchClient` в `src`; если он объявлен и потребляется через конструктор — заменить ❌ на ✅ в строке 529, иначе оставить и добавить строку в `## Долги`.
- [ ] **Шаг 4:** `grep` по `docs`, `ROADMAP.md`, `TEST_COVERAGE_SUMMARY.md`, `README.md` на `69cc6af|571 unit|568` — пусто.
- [ ] **Шаг 5:** закоммитить.

```powershell
git add TEST_COVERAGE_SUMMARY.md docs/SIGNING.md ROADMAP.md
git commit -m "docs: resync version, test counts and signing state with v0.7.1"
```

## Задача 3: дополнить `docs/CI-SETUP.md` фактическими эндпоинтами

**Файлы:**
- Изменить: `docs/CI-SETUP.md` (после раздела GitVerse, строки 35–56)

**Интерфейсы:**
- Использует: ничего из предыдущих задач.
- Даёт: исполнителям задач 5–6 больше не нужен поиск по истории.

- [ ] **Шаг 1:** добавить раздел `## GitVerse: эндпоинты Public API` с точными вызовами: `GET /repos/{o}/{r}/releases/tags/{tag}`, `POST /repos/{o}/{r}/releases`, `PATCH /repos/{o}/{r}/releases/{id}`, `POST /repos/{o}/{r}/releases/{id}/assets?name={file}`, заголовки `Authorization: Bearer`, `Accept: application/vnd.gitverse.object+json;version=1`, и замечание, что `curl.exe` к `api.gitverse.ru` даёт ложный 401 — использовать `Invoke-WebRequest`.
- [ ] **Шаг 2:** добавить раздел `## GitFlic: агент CI` со строкой `Настройки проекта → CI/CD → Агенты`, тип `docker`, и кнопкой «Создать конвейер» для #20/#23.
- [ ] **Шаг 3:** добавить раздел `## Проверка релиза` с командами проверки скачивания: `HEAD` для GitHub/GitLab, `GET` для GitVerse; для GitVerse — пауза 60–150 с, потому что площадка отвечает `429 Too Many Requests`.
- [ ] **Шаг 4:** `docs/CI-SETUP.md` не содержит ни одного реального токена (`gitverse`, `glpat`, `GITVERSE_TOKEN=` с значением).
- [ ] **Шаг 5:** закоммитить.

```powershell
git add docs/CI-SETUP.md
git commit -m "docs(ci): document GitVerse API endpoints, GitFlic agent and release checks"
```

## Задача 4: офлайн-сборка и сверка документации

**Файлы:**
- Изменить: `Directory.Build.props` (группа свойств)
- Создать: `tools/verify-docs.ps1`
- Создать: `tests/OllamaAgent.Tests/ConstantsTests.cs`

**Интерфейсы:**
- Использует: `Directory.Build.props` `<Version>`.
- Даёт: `tools/verify-docs.ps1` возвращает `0` при совпадении и `1` при расхождении; в `Directory.Build.props` строки `NuGetAudit`.

- [ ] **Шаг 1: написать падающий тест на лимиты**

```csharp
[Fact]
public void ConstantsDocumentTheirBounds()
{
    Assert.Equal(8, Constants.MaxToolCallTurns);
    Assert.True(Constants.MinCommandTimeoutSeconds < Constants.DefaultCommandTimeoutSeconds);
    Assert.True(Constants.DefaultCommandTimeoutSeconds < Constants.MaxCommandTimeoutSeconds);
    Assert.True(Constants.MinMaxOutputLength < Constants.DefaultMaxOutputLength);
    Assert.True(Constants.DefaultMaxOutputLength < Constants.MaxMaxOutputLength);
}
```

- [ ] **Шаг 2: запустить и убедиться, что компиляция падает**

Запуск: `dotnet test tests/OllamaAgent.Tests --filter FullyQualifiedName~ConstantsTests`
Ожидается: `error CS0103: Имя "Constants" не существует` — тест в пространстве имён `OllamaAgent.Tests` без `using OllamaAgent.App;`. Добавить `using OllamaAgent.App;` и повторить: PASS — тест документирует границы, а не ищет ошибку в коде.

- [ ] **Шаг 3: написать `tools/verify-docs.ps1`**

Параметры `-Version` (по умолчанию — из `Directory.Build.props`) и `-UnitCount`, `-AcceptanceCount`. Скрипт ищет в `ROADMAP.md`, `TEST_COVERAGE_SUMMARY.md`, `README.md`, `docs/*.md` строки `HEAD \`[0-9a-f]{7}\``, `[0-9]+ unit` и `[0-9]+ acceptance`, и падает, если встреченный коммит не совпадает с `git rev-parse --short HEAD`, а число не совпадает с переданным.

- [ ] **Шаг 4:** прогнать `powershell -File tools/verify-docs.ps1 -UnitCount 580 -AcceptanceCount 7`; ожидается `exit 0` после задач 1–2.

- [ ] **Шаг 5: офлайн-сборка.** В `Directory.Build.props` добавить `<NuGetAudit Condition="'$(CI)' != 'true'">false</NuGetAudit>`; локальная сборка без сети проходит, CI продолжает аудит.

- [ ] **Шаг 6:** убедиться, что `dotnet build OllamaAgent.slnx -c Release -p:NuGetAudit=false` даёт `0 warnings, 0 errors`.

- [ ] **Шаг 7:** добавить вызов `tools/verify-docs.ps1` в `Test` workflow GitHub как отдельный шаг `pwsh` (только на `master`), чтобы документация не отставала от кода.

- [ ] **Шаг 8:** закоммитить.

```powershell
git add Directory.Build.props tools/verify-docs.ps1 tests/OllamaAgent.Tests/ConstantsTests.cs .github/workflows/test.yml
git commit -m "build: allow offline builds and guard docs numbers in CI"
```

## Задача 5: установщики для Windows и Linux

**Файлы:**
- Создать: `packaging/windows/AppxManifest.xml`
- Создать: `packaging/linux/ollama-agent.desktop`
- Создать: `.github/workflows/packaging.yml`
- Изменить: `src/OllamaAgent.App/OllamaAgent.App.csproj` (`ApplicationIcon`, `Packaging`)

**Интерфейсы:**
- Использует: `Directory.Build.props` `<Version>` и `<AssemblyVersion>`.
- Даёт: на теге `v*` артефакт `OllamaAgent-<version>-win-x64.msix` и `OllamaAgent-<version>-linux-x64.deb` в релизе GitHub.

- [ ] **Шаг 1:** добавить `ApplicationIcon` в `csproj` и ресурс `Assets/ollama-agent.ico` (16/32/48/64/128/256 px) — без иконки MSIX-манифест невалиден.

- [ ] **Шаг 2:** написать `packaging/windows/AppxManifest.xml` с `Identity Name="OllamaAgent.App"`, `Publisher="CN=OllamaAgent"`, `Version="$VERSION.0"`, `Executable="OllamaAgent.App.exe"`, `EntryPoint="Windows.FullTrustApplication"`, `Capabilities: runFullTrust`.

- [ ] **Шаг 3:** в `packaging.yml` (job `msix`) собирать `dotnet publish -r win-x64 --self-contained`, подставлять версию через `sed`, упаковывать `MakeAppx pack` на `windows-latest`, проверять установку `Add-AppxPackage -Register` в CI-шаге и сохранять артефакт.

- [ ] **Шаг 4:** `packaging/linux/ollama-agent.desktop` с `Exec=ollama-agent`, `Icon=ollama-agent`, `Categories=Development;Utility;`.

- [ ] **Шаг 5:** в `packaging.yml` (job `deb`) на `ubuntu-latest` собрать `dpkg-deb --build` из `publish/linux-x64` в `/opt/ollama-agent` и `.desktop` в `/usr/share/applications`; установить в контейнере `apt install ./ollama-agent.deb`.

- [ ] **Шаг 6:** подключить `packaging.yml` к `release.yml` через `needs`/`workflow_dispatch`, чтобы артефакты попадали в релиз по тегу.

- [ ] **Шаг 7:** прогнать `act -j msix` локально (или дождаться CI на черновом теге `v0.7.2-rc`), убедиться, что оба артефакта создаются и устанавливаются.

- [ ] **Шаг 8:** закоммитить.

```powershell
git add packaging .github/workflows/packaging.yml src/OllamaAgent.App/OllamaAgent.App.csproj src/OllamaAgent.App/Assets
git commit -m "build: add MSIX and deb packaging from the tagged commit"
```

## Задача 6: автообновление

**Файлы:**
- Создать: `src/OllamaAgent.App/Domain/IUpdateChecker.cs`, `src/OllamaAgent.App/Domain/UpdateChecker.cs`
- Изменить: `src/OllamaAgent.App/Application/ServiceCollectionExtensions.cs`, `src/OllamaAgent.App/UI/ViewModels/MainViewModel.cs` (статус) и `MainWindow.axaml`
- Тест: `tests/OllamaAgent.Tests/UpdateCheckerTests.cs`

**Интерфейсы:**
- Использует: `AppPaths`, `IAppLogger`, `ProductInfo.Version` (существует, `Domain/ProductInfo.cs`).
- Даёт: `record UpdateInfo(Version Version, Uri DownloadUri)`; `interface IUpdateChecker { Task<UpdateInfo?> CheckAsync(Version current, CancellationToken ct = default); }`; в `UpdateChecker` — `internal const string ReleasesApiUrl = "https://api.github.com/repos/adrobotov/OllamaAgent.App/releases/latest"` (в `ProductInfo` поля `HtmlUrl` нет — не ссылаться на него).

- [ ] **Шаг 1: написать падающий тест**

```csharp
[Fact]
public async Task CheckAsyncReturnsNullWhenThePublishedVersionIsNotNewer()
{
    var checker = new UpdateChecker(new StubHttpHandler("{\"tag_name\":\"v0.7.1\",\"assets\":[]}"), ProductInfo.HtmlUrl);
    var result = await checker.CheckAsync(new Version(0, 7, 1));
    Assert.Null(result);
}
```

- [ ] **Шаг 2: запустить и убедиться, что он падает**

Запуск: `dotnet test tests/OllamaAgent.Tests --filter FullyQualifiedName~UpdateCheckerTests`
Ожидается: FAIL — `UpdateChecker` не существует.

- [ ] **Шаг 3: реализовать `UpdateChecker` по GitHub Releases API** (`GET https://api.github.com/repos/adrobotov/OllamaAgent.App/releases/latest`, заголовок `User-Agent: OllamaAgent/<version>`), с `HttpClient` и таймаутом `HttpConnectTimeout`; при `HttpRequestException`/таймауте вернуть `null`, а не бросить.

- [ ] **Шаг 4: написать второй тест:** `CheckAsyncSwallowsNetworkFailure` — `StubHttpHandler` бросает `HttpRequestException`, результат `null`.

- [ ] **Шаг 5:** зарегистрировать `IUpdateChecker` в `AddAgentServices` (`AddSingleton<IUpdateChecker, UpdateChecker>`); `MainViewModel` при `InitializeAsync` делает fire-and-forget проверку (наблюдается `LogIfFaulted`) и при `UpdateInfo` заполняет `UpdateBanner.Text` и `UpdateBanner.LaunchUri`.

- [ ] **Шаг 6:** в `MainWindow.axaml` добавить `Border x:Name="UpdateBanner" IsVisible="{Binding HasUpdate}"`, кнопку «Скачать v{x}».

- [ ] **Шаг 7:** прогнать `dotnet test` — 582 unit + 7 acceptance, coverage ≥ 95%.

- [ ] **Шаг 8:** закоммитить.

```powershell
git add src/OllamaAgent.App/Domain/IUpdateChecker.cs src/OllamaAgent.App/Domain/UpdateChecker.cs src/OllamaAgent.App/Application/ServiceCollectionExtensions.cs src/OllamaAgent.App/UI/ViewModels/MainViewModel.cs src/OllamaAgent.App/UI/MainWindow.axaml tests/OllamaAgent.Tests/UpdateCheckerTests.cs
git commit -m "feat(update): check GitHub releases on startup and offer the download"
```

## Задача 7: локализация UI и лицензия

**Файлы:**
- Создать: `src/OllamaAgent.App/UI/Resources/Strings.ru.axaml`, `Strings.en.axaml`
- Создать: `LICENSE` (MIT, если пользователь не выбрал иначе)
- Изменить: `MainWindow.axaml:142` и прочие литералы `Text=`/`Header=`/`Content=`
- Тест: `tests/OllamaAgent.Tests/UiStringsTests.cs`

**Интерфейсы:**
- Использует: Avalonia `ResourceDictionary`.
- Даёт: ключи `Strings.AppTitle`, `Strings.Send`, `Strings.Cancel` в обоих словарях; тест проверяет, что наборы ключей совпадают.

- [ ] **Шаг 1: написать падающий тест**

```csharp
[Fact]
public void EveryStringInTheRussianDictionaryExistsInEnglish()
{
    var ru = LoadKeys("Resources/Strings.ru.axaml");
    var en = LoadKeys("Resources/Strings.en.axaml");
    Assert.Equal(ru.OrderBy(k => k), en.OrderBy(k => k));
}
```

- [ ] **Шаг 2:** запустить, убедиться, что падает на отсутствии файлов.

- [ ] **Шаг 3:** перенести литерал `LOCAL AI WORKSPACE` и русские подписи в `Strings.ru.axaml`/`Strings.en.axaml`; в XAML — `{DynamicResource Strings.X}`.

- [ ] **Шаг 4:** подключить словарь в `App.axaml`; язык выбирается по `CultureInfo.CurrentUICulture`, fallback — русский.

- [ ] **Шаг 5:** тест проходит; visual smoke: `i18n`-проверка на ширину строки в 200% DPI по `MainWindow` (руками в Avalonia Previewer).

- [ ] **Шаг 6:** `LICENSE` — MIT, с годом 2026 и владельцем `adrobotov`.

- [ ] **Шаг 7:** закоммитить.

```powershell
git add src/OllamaAgent.App/UI/Resources src/OllamaAgent.App/UI/MainWindow.axaml src/OllamaAgent.App/App.axaml tests/OllamaAgent.Tests/UiStringsTests.cs LICENSE
git commit -m "feat(ui): move user-facing strings into resource dictionaries; add MIT license"
```

## Задача 8: гигиена процесса и решения по подписи

**Файлы:**
- Изменить: `docs/SIGNING.md` (раздел Decision)
- Изменить: `README.md` (ссылки на установщики)

**Интерфейсы:**
- Использует: результаты задач 5–6.
- Даёт: документы не обещают того, чего нет.

- [ ] **Шаг 1:** в `README.md` добавить строку «Установка: `.msix` (Windows 10+) и `.deb` (Debian/Ubuntu) в GitHub Releases, SHA-256 рядом с каждым файлом».
- [ ] **Шаг 2:** в `docs/SIGNING.md` явно записать решение по подписи: Sigstore/cosign отложен до появления стабильного канала распространения; interim — checksums + SBOM.
- [ ] **Шаг 3:** закоммитить.

```powershell
git add README.md docs/SIGNING.md
git commit -m "docs: state the packaging channel and the signing decision"
```

## Задача 9: разблокировать GitFlic CI

**Файлы:**
- Изменить: `docs/CI-SETUP.md` (раздел GitFlic)
- Изменить: `ROADMAP.md` (GitFlic-таблица, если статус меняется)

**Интерфейсы:**
- Использует: API GitFlic `POST /project/{o}/{r}/cicd/pipeline/{localId}/restart`.
- Даёт: #20 и #23 завершены.

- [ ] **Шаг 1:** (действие человека) подключить docker-агент: `Настройки проекта → CI/CD → Агенты`.
- [ ] **Шаг 2:** перезапустить `#20` и `#23` через `POST .../cicd/pipeline/{localId}/restart`; проверить, что `test` зелёный, а `release` создал релиз.
- [ ] **Шаг 3:** `gitflic-ci.yaml` — передать `token $t` из `secrets.env`; если конвейер отвечает `403`, значит у агента нет секрета `RELEASE_API_KEY` — добавить его в настройках CI GitFlic.
- [ ] **Шаг 4:** при успехе обновить статус GitFlic в `ROADMAP.md` и `README.md` (убрать «требуется агент»).
- [ ] **Шаг 5:** закоммитить.

```powershell
git add docs/CI-SETUP.md ROADMAP.md README.md
git commit -m "docs(ci): record the GitFlic agent setup and first green release"
```

## Самопроверка

- **Покрытие:** задачи 1–2 закрывают N1–N6; 3 — CI-документацию; 4 — офлайн-сборку и документацию; 5–6 — главный продуктовый пробел; 7 — лицензию и язык UI; 8 — обещания ссылок; 9 — GitFlic.
- **Шаги:** тесты и проверки — конкретны, команды с ожидаемым выводом.
- **Согласованность:** `IUpdateChecker`, `UpdateInfo` определены в задаче 6 и используются в ней же; `ConstantsTests` определён в задаче 4 и не зависит от задач 5–9.
- **На что смотреть:** офлайн-сборка, старт без сети, установка без UAC, DPI/тема и GitFlic — у каждой есть закрепление в задаче-владельце.
