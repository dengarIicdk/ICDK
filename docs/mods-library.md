# Библиотека модов: что перенесено из Dota 2 Mod Manager

ICDK собирает мод из примерочной, но у него не было того, чем D2MM и живёт: библиотеки
нескольких независимых паков, включения без удаления и импорта готовых модов. Это добавлено.

## Модель на диске

```
game/dota_danish/            ← папка, которую движок монтирует при -language danish
  pak01_dir.vpk (+pak01_NN)  Valve, хардлинки — не трогаем никогда
  pak02_dir.vpk              собранный мод примерочной (LanguageMount.ModPakPath)
  pak03…pak29                библиотека, ранняя зона (грузится раньше обычных)
  pak30…pak99                библиотека, обычная зона
  <pak>.off                  мод выключен точечно
  <pak>.moff                 общий выключатель
  icdk.moff                  отметка «моды выключены целиком»
```

Правило зон — из D2MM (`crates/mm-core/src/install/slot_zones.rs`): меньше номер — раньше
монтируется, поэтому «ранние» категории (деревья, река, шейдеры, эффекты героев, оптимизация)
идут в 03–29. Не отдаются: **01** (Valve), **02** (примерочная), **64–67** (пак уведомления D2MM
и паки Minify) — чтобы две программы не дрались за одни файлы.

## Что умеет `Wibe.Core.Mods.ModLibrary`

| Метод | Что делает |
|---|---|
| `List()` | все паки контейнера: слот, файл, размер, состояние (`enabled`/`off`/`masteroff`), название из журнала, признак «мой мод примерочной» |
| `Import(path, title, priority, slot)` | импорт **.vpk**, **.zip** или **папки**: раскладка в свободный слот, запись своего VPK |
| `ImportFiles(files, …)` | то же для уже разобранного набора байтов (используется тестами и API) |
| `SetEnabled(slot, on)` | `.off` / обратно, файл остаётся на диске |
| `SetMaster(on)` | `.moff` на всех паках сразу; свой `.off` каждого мода сохраняется |
| `Remove(slot)` | удалить пак и строку журнала (01 и 02 не удаляются) |

Безопасность импорта (жёстче, чем в D2MM): каждый путь проходит `Wibe.Core.Policy.SafetyPolicy`,
поэтому выбрасываются `scripts/**` (в т.ч. `scripts/items/items_game.txt`), `gameinfo*.gi`,
`bin/**`, `dota.signatures`, `panorama/layout|scripts|styles`, `cfg/**`, `*.dll/*.exe/*.so/*.gi`.
ZIP не может выйти за папку: `..`, абсолютные пути и `:` внутри имени отвергаются целиком,
есть лимиты 512 МБ на файл и 900 МБ на импорт.

## API (локальный сервер ICDK)

| Метод | Назначение |
|---|---|
| `GET /api/library` | `{ ok, folder, master, mods: [{slot, fileName, size, state, title, isSession, source}] }` |
| `POST /api/library/browse` | системный диалог выбора `.vpk`/`.zip` |
| `POST /api/library/import` | `{path, title?, priority?, slot?}` → `{success, message, slot, kept[], dropped[], warnings[]}` |
| `POST /api/library/toggle` | `{slot, on}` |
| `POST /api/library/master` | `{on}` |
| `POST /api/library/remove` | `{slot}` |

Импорт возвращает полный отчёт: что вошло, что выброшено и с каким предупреждением — как в D2MM.

## Интерфейс

`www/mods.html` — страница «Моды» (ссылка в шапке): общий выключатель, список паков со слотами и
размером, переключатели и удаление, две кнопки импорта (файл/папка), переключатель «ранний слот»
и панель отчёта после импорта.

## Проверено

* `dotnet test` — 148 тестов, из них 10 новых (`SlotPolicyTests`, `ModLibraryTests`): зоны и
  резерв слотов, импорт папки с выбросом `scripts/`, импорт VPK с вырезанием таблицы предметов,
  отказ ZIP с `../`, отказ импорта из одних запрещённых путей, `.off`/`.moff` без потери
  состояния, удаление с защитой pak01/pak02, конфликт слотов и зарезервированные слоты.
* Живой прогон на настоящей установке: импорт тестового `.zip` → `pak30_dir.vpk` (2 файла вошли,
  `scripts/items/items_game.txt` и `gameinfo.gi` выброшены), выключение, общий выключатель
  (`pak30_dir.vpk.off.moff`, `icdk.moff`), удаление — контейнер снова содержит только `pak01_*`.

## Каталог с загрузкой (порт `install/installer_downloads.rs` + `catalog/`)

`Wibe.Core.Catalog.CatalogClient` читает JSON каталога, кэширует его на диск и ставит мод в
библиотеку. Настройки — `%LOCALAPPDATA%\ICDK\Catalog\sources.json` (создаётся сама):

```json
{
  "includeAdult": false,
  "sources": [
    { "id": "d2mm", "kind": "d2mm",
      "dataUrls": ["https://raw.githubusercontent.com/h6rd/Dota2PornFx/main/mods.json", …],
      "fileBases": ["https://huggingface.co/datasets/hrdq/Dota2PornFx/resolve/main/assets/files/", …],
      "skipCategories": ["adult","nsfw","news","sites","guides","tools"] },
    { "id": "mine", "kind": "own",
      "dataUrls": ["https://my.site/mods.json"], "fileBases": [] }
  ]
}
```

Два формата:

* **`d2mm`** — то, что публикует Dota 2 Mod Manager: `{"modsData":{"heroes":[{"name","file","preview","meta":{"date"}}]}}`;
  архивы берутся из `fileBases` как `база + категория + "/" + имя файла`, зеркала пробуются по порядку;
* **`own`** — свой список с прямыми ссылками и контрольными суммами:
  `{"v":1,"mods":[{"id","name","category","url","sha256","size"}]}`.

Что делает клиент:

1. `LoadAsync(refresh)` — идёт по `dataUrls` всех включённых источников, разбирает первый удачный
   ответ, кладёт сырой JSON в `catalog-cache.json`; при недоступности сети отдаёт кэш (`cached: true`).
2. `Search(index, q, cat)` — поиск по имени/категории, свежие сверху.
3. `InstallAsync(mod, source, library)` — по очереди пробует все адреса архива, проверяет
   `sha256` (если известен), потолок 900 МБ, и отдаёт файл в `ModLibrary.Import` — то есть мод
   проходит тот же фильтр путей (`scripts/**`, `gameinfo*`, `bin/**`) и попадает в свободный слот.
   Категории `trees/river/shaders/herofx/ranged-attack/hero-items/optimization` ставятся в
   раннюю зону `pak03–29` автоматически (`CatalogPriority.IsPriority`).

API: `GET /api/catalog?q=&cat=&refresh=1`, `POST /api/catalog/install {key, priority?, slot?}`,
`GET /api/catalog/job` (прогресс в байтах), `POST /api/library/*`. Установка идёт в фоне — страница
не висит на скачивании, а поллит прогресс.

Проверено вживую (локальный HTTP-каталог, `own`-формат): каталог загрузился по HTTP (1 мод),
`POST /api/catalog/install` скачал 310 байт, sha256 совпал, и установка остановилась на штатной
проверке «Dota 2 запущена» — потому что игра была открыта. Полный цикл «скачал → проверил →
пак в слоте → таблицы выброшены» закрыт юнит-тестами (`CatalogClientTests`), в том числе подмена
зеркала и неверный sha256.

## Что из D2MM ещё не перенесено (следующие шаги)

1. **Объединённые паки** (несколько модов в один слот) и пересборка при изменении состава —
   `formats/vpk_pack.rs`, `install/installer_repack.rs`.
2. **Проверка мода (doctor)**: анимации, частицы, недостающие дочерние эффекты —
   `app/mod_doctor.rs`; у ICDK уже есть `Wibe.Core.Diagnostics.Doctor`, нужен слой именно для
   чужих паков.
3. **Minify**: паки 65–67 уже зарезервированы, нужен разбор его настроек и совместная работа.
4. **Пресеты-файлы `.d2mm` и обмен ими**, «готовые наборы» сообщества.
5. **Античит-страж** из соседнего проекта (`Z:\Free-Pi-Projects\dota2modmanager\vacguard`):
   пины SHA1 на gameinfo/`dota.signatures`, запрет `pak64_dir.vpk` и `scripts/items/**`.
   Эндпоинты библиотеки уже отдают `dropped[]`, осталось вынести проверку в `gate` перед запуском.
