# Данные района (OSM)

- **Лицензия:** © OpenStreetMap contributors, [ODbL](https://www.openstreetmap.org/copyright).

## Основной район — `map.osm`

- **Источник:** экспорт напрямую с [openstreetmap.org](https://www.openstreetmap.org/) (OSM XML 0.6).
- **Файл в проекте:** `Assets/Source/map.osm`
- **Запечённые ассеты по умолчанию:** `CityModel_map`, `CityBake_map` (сцена `City_Prototype`).

### Bbox

Из элемента `<bounds>` файла `map.osm`:

| | |
|--|--|
| minlat | 52.5545480 |
| minlon | 13.3776620 |
| maxlat | 52.5567240 |
| maxlon | 13.3826830 |

Примечание: в `DOC/tasks/TASK-001-osm-to-citymodel.md` указан приблизительный bbox ≈ 52.553081, 13.377045, 52.557431, 13.387088 (~680×480 м). Фактические границы файла **уже**, чем эта оценка. Для импорта и отчётов использовать значения из `<bounds>` выше.

### Дата выгрузки

Приблизительно **2026-11-25** (по LastWriteTime файла на диске на момент TASK-001/1A; точная дата экспорта с сайта неизвестна).

## Альтернативный район — `export(1).osm` (вариант B, только локально)

- **Источник:** выгрузка **Overpass API** (в шапке файла: `generator="Overpass API …"`, `osm_base` 2026-11-25).
- **Файл:** положить вручную в `Assets/Source/export(1).osm` — **в git не коммитится** (`.gitignore`).
- **Особенности:** в файле **нет** элемента `<bounds>`; границы сетки задаёт импортёр по охвату данных (см. статистику после Import).
- **Запечённые ассеты:** `CityModel_export(1)`, `CityBake_export(1)` — **City → Import OSM** и **City → Bake Grid**; bake для крупного района может превышать лимит GitHub (100 МБ) и тоже остаётся локальным.
- **Сцена:** переключение района — назначить модель и bake в `CityInstaller`; по умолчанию в `main` — пара `map`.

## Именование bake

После параметризации меню Bake Grid выходные файлы именуются по суффиксу модели: `CityModel_{name}` → `CityBake_{name}.asset` (например `export(1)` → `CityBake_export(1).asset`).