# Ollama Agent

Кроссплатформенный desktop-агент на C#/.NET и Avalonia для локальных моделей Ollama.

## Возможности

- Чат с Ollama через `http://localhost:11434/api/chat`.
- Расширенный Markdown: заголовки, списки, таблицы, код и HTML-представление через Markdig.
- LaTeX сохраняется в сообщениях в формате `$...$` и `$$...$$` для отображения math-рендерером UI.
- Копирование любого сообщения и выделяемый текст ответа.
- Инструменты: файловая система, bounded read-only project analyzer с анализом `.csproj`, approval-gated запуск `dotnet test` для выбранного проекта и поиск по локальной документации, процессы, shell/терминал, компиляторы и build-утилиты, Git/GitHub с разделением read-only и write-операций, preview команды перед approval, видимый workflow-журнал с раскрытием полного результата, а также DuckDuckGo web search.
- Windows (`cmd.exe`) и Linux/macOS (`/bin/sh`) определяются автоматически.

## Запуск

1. Установите Ollama и загрузите модель, например `ollama pull llama3.2`.
2. Запустите `dotnet run --project src/OllamaAgent.App`.

Проверка: `dotnet test OllamaAgent.slnx`.

## Сборка и релиз

- Готовые релизы: [GitHub Releases](https://github.com/adrobotov/OllamaAgent.App/releases) и [GitLab Releases (hub.mos.ru)](https://hub.mos.ru/avdrobotov/ollamaagent-app/-/releases).
- `Build` и `Test` запускаются GitHub Actions для push в `master` и pull request.
- Релиз создаётся автоматически при отправке тега вида `v1.0.0`.
- Релиз содержит self-contained архивы для Windows x64, Linux x64 и macOS ARM64.
- Для GitLab CI/CD на `hub.mos.ru` используется `.gitlab-ci.yml`: push и merge request запускают тесты, а тег `v*` публикует платформенные архивы и создаёт GitLab Release.

## Безопасность

Безопасный режим инструментов включён по умолчанию: доступ к каталогам ограничен рабочим проектом, команды проходят allowlist, сетевой доступ отключён, а опасные операции требуют подтверждения. В настройках можно явно включить режим разработчика (`unrestricted tools`), который снимает часть этих ограничений; используйте его только для доверенных локальных сценариев. Инструменты всё равно выполняются с правами текущего пользователя и не являются sandbox.
