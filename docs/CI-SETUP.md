# Настройка CI/CD на различных платформах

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
