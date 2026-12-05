# ICDK — примерочная Dota 2

[![Release](https://img.shields.io/github/v/release/dengarIicdk/ICDK?label=%D1%81%D0%BA%D0%B0%D1%87%D0%B0%D1%82%D1%8C)](https://github.com/dengarIicdk/ICDK/releases/latest)

**Скачать: [ICDK_Setup_v1.5.0.exe](https://github.com/dengarIicdk/ICDK/releases/download/v1.5.0/ICDK_Setup_v1.5.0.exe)** (~360 МиБ)

**Сайт проекта: [dengariicdk.github.io/ICDK](https://dengariicdk.github.io/ICDK/)** — возможности, установка и ответы на вопросы.

Три шага — и играй:

1. Скачать `ICDK_Setup_v1.5.0.exe` и запустить. SmartScreen может предупредить о
   неподписанном файле: «Подробнее» → «Выполнить всё равно». Установщик сам найдёт Dota 2
   через Steam и подставит диск кэша.
2. «Установить ICDK →». На столе появится `ICDK`.
3. Выбрать героев и скины → «Собрать мод» → «Играть». Мод ляжет в
   `game/dota_danish/pak02_dir.vpk`; `gameinfo.gi` и подписи Valve не меняются.

Требования: Windows 10/11 x64, **Steam с установленной Dota 2**, WebView2 Runtime (есть в
Windows 11 и почти всегда в Windows 10; без него интерфейс откроется в браузере).
Проверено на чистой установке в пустую папку и чистом профиле настроек.

Контрольная сумма скачанного файла:

```
SHA256  ad248615947471b337497faa5698aa18cfa6657ed0ad115eee3c6be192978172
```

> Исходники в репозитории, готовый установщик — в
> [Releases](https://github.com/dengarIicdk/ICDK/releases). Бинарники не лежат в git
> из-за размера; собираются `publish.ps1`.

Локальный менеджер косметики Dota 2: арканы, личности, Immortals, сеты и мир. Мод собирается
в **отдельный пак в языковой папке игры** (`game/dota_danish/pak02_dir.vpk`), поэтому Source 2
монтирует его сам — **без инжекта в процесс, без правки подписанных файлов Valve, без оверлеев**.

```
game/dota/gameinfo.gi          не изменяется ни на байт (сверяется до/после сборки; Valve обновляет файл вместе с игрой)
game/bin/win64/dota.signatures не изменяется
dota_danish/pak01_*.vpk        официальная русская озвучка, хардлинки под родными именами
dota_danish/pak02_dir.vpk      наш мод + русская локализация интерфейса
dota_danish/maps/dota.vpk      ландшафт (если выбран)
```

Снятие мода — удаление одной папки `game/dota_danish`.

## Возможности

- **127 героев, 10 982 предмета** — каталог читается из пака игры и кэшируется по `buildid`.
- **Примерка на много героев** сразу: сеты, арканы, личности, отдельные слоты, стили, насмешки.
- **Один `pakNN_dir.vpk`** на всех выбранных героев — сборка через Rust-ядро (`mm-core`).
- **Каталог с загрузкой**: JSON-каталог D2MM (или свой список), зеркала, проверка sha256,
  установка в фоне с прогрессом — вкладка «Каталог» на странице «Моды».
- **Библиотека модов** (как в Dota 2 Mod Manager): несколько независимых паков в свободных слотах
  `pak03…pak99`, включение/выключение без удаления (`.off`), общий выключатель (`.moff`),
  импорт готовых `.vpk`/`.zip`/папок с выбросом `scripts/**`, `gameinfo*`, `bin/**` —
  страница «Моды» в шапке, см. [`docs/mods-library.md`](docs/mods-library.md).
- **Иконки без интернета и без распаковки VPK**: готовый кэш `ICDK_AssetVault`
  (`temp/icons/icons_v10`, 12 871 PNG). Пак игры декодируется только если кэша нет.
- **3D-примерка (Beta)** на three.js: тело героя и предметы берутся из `<vault>/meshes` и
  `<vault>/temp/meshes`. По умолчанию включён быстрый 2D-режим.
- **Русский интерфейс при `-language danish`**: наши `*_danish.txt` перекрывают официальный
  датский перевод из `dota/pak01.vpk` (см. «Локализация»).
- **Свой тёмный установщик** с payload в хвосте exe, ярлыками, записью в «Программы и компоненты»
  и рабочим удалением.
- Пресеты, ландшафты мира, лендинг в `site/`.

## Как это работает

```
items_game.txt / модели из game/dota/pak01_dir.vpk
        │  Rust-ядро (mm-core) собирает ассеты выбранных героев
        ▼
game/dota_danish/pak02_dir.vpk
   models/… particles/… materials/… panorama/… soundevents/…
   resource/localization/*_danish.txt      ← русский интерфейс
        ▼
Dota 2 запускается через Steam с -language danish
   движок сам монтирует pak02 поверх pak01 → скины видны в меню и в матче
```

Почему `danish`: неизвестное значение `-language` не создаёт search path, а официальный
Steam-язык `danish` гарантированно существует. Русский текст и озвучка остаются, потому что
паки `dota_russian/pak01_*` линкуются в `dota_danish/` **под родными именами** — переименование
в `pak02_*` ломало внутренний индекс томов и давало
`FATAL ERROR: Error reading from loaded packed store "…pak02_135.vpk"`.

## Локализация

При `-language danish` движок берёт строки из `*_danish.txt` **внутри `.vpk`**; распакованные
`.txt` в `game/dota_danish/resource/` стоят ниже `.vpk` в таблице `[Filesystem]` и игнорируются.

`LanguageMount`:

1. читает из `game/dota/pak01_dir.vpk` и языковых паков все `*_russian.txt`
   (`resource/localization/**`, включая `dota_russian.txt`, `gameui_russian.txt`, `abilities_russian.txt`);
2. переименовывает их в `*_danish.txt`, меняет заголовок `"Language"` на `danish`, сохраняет
   кодировку и BOM;
3. снимает родовые варианты Valve — ключи `"npc_dota_hero_antimage:n"` и значения
   `"#|m|#Anti-Mage"`. Язык `danish` родов не знает, и без этого валидатор выбрасывал токены
   (`LOCFAIL … uses a gender not valid`);
4. вливает результат в `pak02_dir.vpk` (проверка чтением перед заменой) — при занятом паке
   кладёт локализацию отдельным `pak03_dir.vpk`.

Кэш: `%LOCALAPPDATA%\ICDK\LocalizationCache\v3-danish` (пересобирается при обновлении паков игры).

Проверено живым запуском: `0 FATAL`, `0 LOCFAIL`, главное меню — «ГЕРОИ · АРСЕНАЛ · ПРОСМОТР ·
БАЗА ЗНАНИЙ · ИГРОТЕКА · ИГРАТЬ».

## Кэш ICDK AssetVault

Готовый кэш ищется в одном месте (`Wibe.Core/Cache/AssetVaultLocator`):

1. переменная `WIBE_CACHE`;
2. `cachePath` из `%LOCALAPPDATA%\ICDK\UserData\settings.json`;
3. готовый `X:\ICDK_AssetVault` на любом диске (самый наполненный);
4. `%LOCALAPPDATA%\ICDK\AssetVault`.

| Папка | Внутри | Кто читает |
|---|---|---|
| `meshes/hero-*.glb` | тела героев + `_meshinfo.json` | 3D-примерка |
| `temp/meshes/<модель>__<слот>/` | готовые `.glb` предметов | 3D-примерка |
| `temp/icons/icons_v10/` | 12 871 PNG; имя = `image_inventory` с `/` → `_` | `/api/img` |
| `temp/meta`, `cache/` | метаданные и vpk-блоб конвейера | сам конвейер |

Кэш только читается; пишем мы лишь в `<vault>/meshes`.

## Установка

1. Скачать `ICDK_Setup_v<версия>.exe` (собран `publish.ps1`).
2. Запустить, проверить папку установки, папку Dota 2 и диск кэша — установщик сам подставляет
   найденный `X:\ICDK_AssetVault`.
3. «Установить ICDK →». Ярлыки на столе/в Пуске, запись в реестре, удаление — через
   «Программы и компоненты» (или `ICDK_Setup_v<версия>.exe --uninstall`).

Молчаливая установка:

```powershell
dist\ICDK_Setup_v1.5.0.exe --silent --dir "C:\ICDK" --cache "Z:\ICDK_AssetVault" --no-run
```

Требования: Windows 10/11 x64, Steam с Dota 2, WebView2 Runtime (без него установщик покажет
резервный экран, приложение всё равно работает).

## Запуск из исходников

```powershell
dist\ICDK.exe                          # окно-лаунчер + веб-интерфейс на 127.0.0.1:17890
dist\ICDK.exe --headless-server        # только сервер (для проверок)
dist\ICDK.exe --no-browser             # без авто-открытия браузера
```

## Сборка

```powershell
powershell -ExecutionPolicy Bypass -File publish.ps1
```

Скрипт:

1. собирает Rust-ядро `src/Wibe.RustBuilder` (`rustup run stable-x86_64-pc-windows-gnu cargo build --release`);
2. пакует `bin/` (Source2Viewer-CLI + нативные библиотеки) в `scratch/engine.zip` и вшивает в exe;
3. публикует `Wibe.Server` одним self-contained файлом → `dist\ICDK.exe`;
4. собирает установщик и приклеивает `ICDK.exe` в хвост **без сжатия**
   (int64 длина + magic `ICDKRAW1`) → `dist\ICDK_Setup_v<версия>.exe`.

Нужны: .NET 8 SDK, Rust (stable, `x86_64-pc-windows-gnu`), `bin\Source2Viewer-CLI.exe`.

## API

| Метод | Назначение |
|---|---|
| `GET /api/state` | готовность, buildid, языковая папка, слоты |
| `GET /api/heroes` | герои, личности, обложки |
| `GET /api/hero?folder=axe` | слоты, полки, предметы |
| `GET/POST /api/loadout` | примерка на много героев |
| `POST /api/compile` | собрать один pak из всех выбранных героев |
| `POST /api/decompile` | убрать все наши паки и примерку |
| `GET/POST /api/presets` | пресеты |
| `GET /api/img?inv=…` | иконка предмета (кэш AssetVault → пак → заглушка) |
| `GET /api/mesh/hero?folder=…`, `/api/mesh/item?itemId=…` | `.glb` для 3D |
| `POST /api/launch` | запуск Dota 2 через Steam |
| `GET /api/session` | активен ли мод (`dota_danish/pak02_dir.vpk`) |
| `GET /api/icons` | статус кэша иконок |

CLI: `wibe doctor`, `wibe econ --hero axe`, `wibe overlay --hero axe --pick weapon=13927`,
`wibe overlay --status|--revert|--launch --condebug`.

## Тесты

```powershell
dotnet test tests/Wibe.Tests/Wibe.Tests.csproj
```

137 тестов: VPK-writer/reader, мм-ядро и сборка паков, монтирование `dota_danish` (нативные
`pak01_*` + наш `pak02_dir.vpk`), локализация (родовые варианты, `_danish`), установщик
(payload raw, отсутствие lock-ошибки), кэш AssetVault, каталог, бренд.

Тяжёлые проверки каталога и неизменности заблокированных героев можно исключить:

```powershell
dotnet test --filter "FullyQualifiedName!~LockedHeroesImmunity&FullyQualifiedName!~AllHeroItemsCatalogLock"
```

## Структура репозитория

```
src/Wibe.Server        веб-сервер (HttpListener), окно-лаунчер, языковой контейнер, кэш
src/Wibe.Core          VPK, KeyValues, каталог косметики, сессии мода, сбока
src/Wibe.Installer     тёмный установщик (WebView2, payload в хвосте)
src/Wibe.Cli           CLI wibe
src/Wibe.RustBuilder   Rust-ядро (mm-core) — сборка ассетов в pak
tests/Wibe.Tests       xUnit
site/                  лендинг
installer/             лицензия и старые артефакты Inno Setup (не используются)
publish.ps1            сборка релиза
```

## Безопасность и ограничения

- `game/dota/gameinfo.gi`, `gameinfo_branchspecific.gi`, `game/dota_russian/gameinfo.gi` и
  `game/bin/win64/dota.signatures` не изменяются; `gameinfo` только чистит легаси-патчи старых версий.
- Никакого `pak64_dir.vpk`, инжекта и сторонних файлов в базовой папке игры.
- Контейнер `game/dota_danish/` полностью наш: официальные паки в нём — хардлинки, поэтому места
  почти не занимают, а удаление контейнера игру не портит.
- 3D-примерка помечена Beta: часть моделей может требовать пересборки кэша.

## Журнал изменений

### 1.5.0
- **Раскладку по вкладкам теперь считает сервер.** `/api/hero` отдаёт `tabs`: предметы встают
  в свои слоты в проверенном порядке («Оружие», «Голова», «Доспех», «Спина» и т.д.),
  отдельными вкладками идут «Эффекты», «Питомцы» и «Насмешка». Папки со скриншотов больше
  не подменяют раскладку — они только добирают то, чего нет в каталоге.
- `/api/hero` без `?folder=` отвечает 400 с подсказкой: раньше молча отдавался Axe и это
  путало и клиент, и скрипты.
- Личности-автоматоны (Lich, Sven, Pugna, Lifestealer, Tidehunter) — свои карточки в сетке
  героев и свой раздел внутри карточки героя; арт личности берётся из карточки коллекции,
  а не из несуществующего `/art/personas/<id>.jpg`.
- Сборка персон: тело героя подменяется в паке (`NewPersonaBuildTests`, `PersonaSetBuildTests`),
  в `arcana-bases.json` добраны базы.
- `gameinfo.gi` больше не прибит хешем: проверяется инвариант «файл на месте и без чужих
  `SearchPaths`», потому что Valve обновляет его вместе с игрой (`SignedClientGuardTests`).

### 1.4.9
- **Доп. слоты больше не пустуют.** Причина была в двух местах: функцию `canonicalSlot`
  дважды объявляли (вторая версия для полок перекрывала разбор слотов предметов), а полоса
  «Надето» читала только серверные полки, игнорируя разделы по скриншотам магазина.
  Теперь костюм, питомец, насмешка и прочие «доп.» вещи встают в свой квадрат и в полосу.
- Раздел «Насмешка» в каталоге скриншотов хранил слот `misc` — из-за этого вещь
  выбиралась, но не находила свой слот; исправлено у 143 карточек.
- Уведомление «иконки из AssetVault…» больше не всплывает каждые 20 секунд: показывается
  один раз на новое сообщение.
- 3D-подиум больше не пишет свои отладочные строки в полосу «Надето».
- **Арт вынесен в отдельный репозиторий [ICDK-Assets](https://github.com/dengarIicdk/ICDK-Assets)**
  (GitHub Pages): если картинки нет рядом с приложением и внутри сборки, она догружается
  оттуда и кэшируется в `%LOCALAPPDATA%\ICDK\RemoteCrops`. Адрес переопределяется
  переменной `ICDK_IMAGES_BASE`.

### 1.4.8
- «Снять всё» теперь сразу чистит полосу «Надето»: раньше она оставалась до перезагрузки
  страницы, хотя на сервере образ уже снят.
- Добавлены сценарные тесты `tools/flows.js` (10 сценариев) и визуальный прогон
  `tools/visual_sweep.js` с локальной Qwen3-VL: 28 страниц без замечаний.
- `tools/eyes.js`: обход вкладок по `data-shelf` (индексы съезжали после перерисовки),
  автоподпись проблемных кадров локальной моделью (`--vision`).

### 1.4.7
- Сверка всех разделов со скриншотами `Heroes/`: 9 493 карточки — id, имя, слот и
  путь картинки совпадают с `items_game.txt` и `crops/items/...`, расхождений нет.
- Закрыты пустые разделы, где скриншоты есть, а карточек не было: костюмы Diretide
  (15 героев), Hero Base, способности (Power Cogs, Spiderling, Spirits, Plague Wards,
  Golem, Supernova, Tombstone, Nether Ward, Treants, Frozen Sigil) и спина личности
  Mirana (Dragons Blood). Карточки собраны из `items_game` (название, слот, редкость).
- `tools/fill_sections.py` — повторяемая сверка и догрузка разделов из `items_game`;
  `/api/diagnostics` теперь ругается и на пустые разделы, а не только полки.
- У костюмов и наборов на карточке портрет героя вместо тёмного баннера.

### 1.4.6
- Вкладка «★ Аркана» больше не пропадает у героев с папками сетов из магазина
  (Rubick, Drow, Tidehunter и остальные): полка аркан теперь вставляется в списки,
  собранные из скриншотов.
- Диагностика: `/api/diagnostics` сверяет «каталог знает» и «на полке лежит» по каждому
  герою; `node tools/audit.js` печатает пропуски и возвращает код 1.
- `node tools/shots.js` — скриншоты страниц героев в headless Edge + проверка пустых полок.
- Версия живёт только в `Directory.Build.props`, `VersionSingleSourceTests` не даёт
  снова захардкодить номер в csproj.

### 1.4.5
- Арканы снова на полке «Arcana и личности»: фильтр выбрасывал все арканы,
  меняющие модель героя (Drow, Terrorblade, Juggernaut, Nevermore, Legion, Pudge,
  Monkey King, Earthshaker, Ogre Magi, Windranger, Tidehunter) — было 0, стало все 11.
- Аркана без default-слота (Io — Benevolent Companion) больше не теряется: полка
  добирает её прямо из каталога, страница Io перестала быть пустой.
- Личности: все 12 предметов `persona_selector` (Invoker, Anti-Mage, Pudge, Dragon Knight,
  Mirana, Crystal Maiden, Phantom Assassin, Axe, Oracle, Morphling, Legion, Bristleback).
- Контейнер `dota_danish`: чужой `pak02_dir.vpk` (копия базового пака от старой сборки)
  теперь распознаётся и удаляется, а не монтируется как мод.
- «Maw of the Megalodon - Base» → «Maw of the Megalodon» на полке.
- Тесты `CosmeticShelvesTests`, всего 181 зелёный.

### 1.4.4
- Починка после старых сборок: в `game/dota` больше не остаются обрубки паков
  (`pak01_dir_135.vpk`, `pak02_*`), из-за которых игра падала с
  `FATAL ERROR: Error reading from loaded packed store`. Чистка идёт при старте,
  перед каждым запуском игры и по кнопке **«Починить паки»**.
- Если `console.log` содержит такое падение, лаунчер прямым текстом пишет, на каком паке
  упал и что делать: «Починить паки», затем проверка целостности в Steam.
- Новые тесты `GameRepairTests`: лишним считается только наш мусор, `pak01_dir.vpk`
  и `pak01_NNN.vpk` от Valve не трогаются никогда.

### 1.4.2
- `dota_danish/pak01_*` — официальная озвучка под родными именами; наш мод — `pak02_dir.vpk`
  (исправлен `FATAL ERROR … pak02_135.vpk`).
- Русский интерфейс при `-language danish`: `*_danish.txt` внутри `pak02_dir.vpk`,
  `LOCFAIL = 0`. На чистой установке, пока мод не собран, локализация кладётся отдельным
  `pak03_dir.vpk` — меню русское сразу после установки.
- Установщик: payload читается с общим доступом, `.part` переименовывается после закрытия потока,
  повтор до 30 с, лог ошибок, версия 1.4.2, анимированный Shadow Fiend в шапке.
- Каталог лаунчера: личности — переключатель на странице героя, 2D по умолчанию, «3D Beta»,
  панель «Надето», вкладки разделов без дублей, иконки из AssetVault.
- Кэш: единый резолвер, защита от перезаписи базового пака игры, ретраи записи.

### 1.4.0
- 3D-подиум на three.js, единый бандл, `mesh/meta`, удаление Babylon.

### 1.3.x
- Свой установщик вместо Inno Setup, WebView2, payload в хвосте.

Проверка лаунчера и список найденных багов: [`docs/REVIEW.ru.md`](docs/REVIEW.ru.md).
Живые прогоны: `smoke.js` (маршруты + ошибки JS), `measure.js` (геометрия через CDP)
и `tools/eyes.js --all` (все 127 героев: пустые вкладки, битые картинки, выезд, обрезка текста).
