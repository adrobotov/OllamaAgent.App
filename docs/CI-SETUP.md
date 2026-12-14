# Настройка CI/CD на различных платформах

## Подпись артефактов (все платформы)

Релизные workflows подписывают архивы cosign. Нужны два секрета на каждой платформе,
где публикуются архивы:

| Секрет | Значение |
|---|---|
| `COSIGN_PRIVATE_KEY` | содержимое `cosign.key`, созданного `tools/generate-signing-key.ps1` |
| `COSIGN_PASSWORD` | парольная фраза этого ключа |

Публичный ключ `packaging/cosign.pub` коммитится в репозиторий и служит выключателем: пока
его нет, шаги подписи пропускаются с предупреждением; когда он есть, отсутствие секрета
валит релиз. Порядок генерации и проверки — в [`docs/SIGNING.md`](SIGNING.md).

## GitVerse

GitVerse использует GitHub-совместимый формат workflows в `.github/workflows/` или `.gitverse/workflows/`.

### Настройка проекта

1. Перейдите в **Настройки** → **CI/CD**
2. Убедитесь, что включён переключатель **CI/CD**
3. Выберите источник конфигурации:
   - **Использовать конфигурацию из `.gitverse/workflows`** (рекомендуется)
   - **Использовать конфигурацию из `.github/workflows`**

### Структура

```
.gitverse/
  workflows/
    release.yml    # релиз при тегах v*
```

или

```
.github/
  workflows/
    test.yml
    build.yml
    release.yml
```

### Секреты

Релизный workflow `.gitverse/workflows/release.yml` создаёт релиз через
[Public API](https://gitverse.ru/docs/developers/public-api/releases)
(`https://api.gitverse.ru/repos/{owner}/{repo}/releases`) и требует секрет
`RELEASE_API_KEY` с правами **Репозитории → Запись**:

1. **Настройки профиля** → **Управление токенами** → имя токена, чекбокс **Репозитории**,
   **Генерировать токен**. Значение показывается один раз, копируйте его сразу.
2. Репозиторий → **Настройки** → **Секреты и переменные** → **Секреты** → **Добавить**.
3. Имя — `RELEASE_API_KEY`, значение — скопированный токен.

Имя выбрано без префикса `GITVERSE_`: раздел
[Секреты и переменные](https://gitverse.ru/docs/cicd/docs/secrets-and-variables)
резервирует префиксы `GITHUB_`, `GITLAB_`, `GITEA_` и `GITVERSE_` за платформой.

Без секрета шаг создания релиза падает с сообщением
`Secret RELEASE_API_KEY is not set for this repository`.

Ограничения облачного раннера, на которые рассчитан workflow: 30 минут на job,
отсутствие кеша и Docker. Поэтому пять платформ публикуются в одном job, а не через
matrix: перенос ~400 МБ архивов между job'ами упирается в квоту артефактов 500 МБ.
Контрольные суммы отгружаются файлом `SHA256SUMS.txt`, потому что расширение `.sha256`
не входит в список допустимых форматов ассетов релиза.

## GitFlic

GitFlic использует файл `gitflic-ci.yaml` в корне репозитория.

### Настройка проекта

1. Перейдите в **Настройки** → **Настройка CI/CD**
2. В поле **Путь конфигурационного файла** укажите: `gitflic-ci.yaml`
3. Убедитесь, что есть активные агенты (раннеры):
   - Перейдите в **Настройки** → **Агенты CI/CD**
   - Проверьте, что есть хотя бы один активный агент

### Структура

```
gitflic-ci.yaml    # в корне репозитория
```

### Формат

Синтаксис близок к GitLab CI:
- `stages` — список стадий
- Задачи с `stage`, `image`, `script`, `rules`, `needs`
- Переменные через `variables`

## GitHub Actions

GitHub Actions использует `.github/workflows/*.yml`.

### Автоматически

Файлы в `.github/workflows/` обнаруживаются автоматически.

### Секреты окружения

Секреты, заведённые в **Settings → Environments → <имя> → Environment secrets**, видны только
той job, которая объявила `environment: <имя>`. Если ключ подписи лежит в окружении, а job его
не называет, `${{ secrets.COSIGN_PRIVATE_KEY }}` подставляется пустым и подпись падает. В
`.github/workflows/release.yml` job `publish` поэтому объявляет `environment: Standart`.

## Mos.Hub (GitLab CE/EE)

Mos.Hub использует стандартный GitLab CI формат `.gitlab-ci.yml`.

### Автоматически

Файл `.gitlab-ci.yml` в корне обнаруживается автоматически.

## SourceCraft

SourceCraft использует `.sourcecraft/ci.yaml`.

### Структура

```
.sourcecraft/
  ci.yaml
```

### Секреты нужно объявлять явно

SourceCraft не подставляет секреты репозитория в окружение джобы автоматически. Секрет попадает
в кубик только если конфигурация назовёт его через `${{ secrets.<имя> }}` в блоке `env`:

```yaml
- name: build-all
  image: mcr.microsoft.com/dotnet/sdk:10.0
  env:
    COSIGN_PRIVATE_KEY: ${{ secrets.COSIGN_PRIVATE_KEY }}
    COSIGN_PASSWORD: ${{ secrets.COSIGN_PASSWORD }}
```

Без этого `tools/sign-artifacts.sh` видит пустой ключ и отказывается публиковать неподписанные
артефакты, а платформа падает на отсутствующих в `artifacts.paths` файлах `.sigstore.json`.

## Troubleshooting

### "Ожидает выполнения" на GitFlic/GitVerse

1. **Проверьте агенты/раннеры:**
   - GitFlic: Настройки → Агенты CI/CD
   - GitVerse: Настройки → Раннеры

2. **Убедитесь, что CI/CD включён:**
   -GitFlic: Настройки → Настройка CI/CD
   - GitVerse: Настройки → CI/CD

3. **Проверьте путь к конфигурации:**
   - GitFlic должен использовать `gitflic-ci.yaml`
   - GitVerse может использовать `.github/workflows` или `.gitverse/workflows`

4. **Создайте конвейер вручную:**
   - GitFlic: CI/CD → Конвейеры → Создать конвейер
   - GitVerse: Actions → New workflow

### Нет раннеров

Если у проекта нет активных раннеров:
- **GitFlic**: используйте публичные раннеры или настройте собственный агент
- **GitVerse**: проверьте, доступны ли раннеры для вашего плана/организации

### Конвейер не запускается при теге

Проверьте правила запуска:
```yaml
rules:
  - if: $CI_COMMIT_TAG =~ /^v.*/
```

Убедитесь, что тег соответствует паттерну `v*` (например, `v0.7.0`).
