# REPORT-016 — Layers Viewer и экспорт (TASK-016)

- Ветка: `task/016-layers-viewer-export`
- Модель: Composer 2.5

## 16A — пустое окно на `CityBake_export(1)`

### Измерения (Editor, `CityBake_export(1)`, view ≈ 720×272 px)

| Параметр | До исправления (типичный сбой) | После Fit / сброса вида (16A) |
|----------|--------------------------------|-------------------------------|
| w×h bake | 3324×4298 | 3324×4298 |
| `_tex` | 3324×4298 | 3324×4298 |
| `_zoom` | 1 (или >0,25) | **0,0633** |
| `_pan` | остаточный от `map`, часто вне view | **(254,8; 0)** |
| view rect | ≈ 720×272 | ≈ 720×272 |
| requiredFitZoom | **0,0633** | — |
| drawable в view | карта вне видимой области | **210,4×272** (влезает) |

### Объяснение симптома

Bake и текстура создаются корректно. Визуально «пустое» окно объясняется **неотсбрасываемым `pan`/`zoom` после работы с `map`** (карта уезжает за пределы view) и **нижним порогом зума 0,25**, который не давал вписать `export(1)` (нужен zoom ≈ 0,063).

При `pan = (0,0)` и `zoom = 1` виден левый верхний фрагмент — это не «пустой экран»; пустой кадр — сочетание pan + невозможность уменьшить zoom.

**Проверено в Editor:** Fit (F / кнопка) и сброс вида при смене bake работают на `CityBake_export(1)`; карта вписывается целиком.

### Сохранение выбора bake — проверено в Editor

- `[SerializeField]` на полях окна + `EditorPrefs` для пути bake.
- После **перекомпиляции** и **входа/выхода Play Mode** выбранный bake остаётся (проверено: `CityBake_export(1)` / `CityBake_map`).

### Исправления 16A

`EditorPrefs`, Fit / **F**, `HelpBox`, `MinZoom = 0,01`. **16B:** `_pendingFit` только на `EventType.Repaint` (деталь реализации, контракт TASK не менялся).

---

## 16B — модель, пресеты, раскладка

### Поведение по bake / model (ADR-005 §2)

- Суффикс модели из имени bake: `CityBake_export(1)` → `CityModel_export(1)` (скобки в имени asset учтены).
- Пресеты переходов (Panke, двор и т.д.) показываются **только** при `CityBake_map`.
- При смене bake в тулбаре вызывается `TryAssignModelFromBake()`; при **OnEnable** автоподбор **только если `_cityModel == null`** (16C в том же коммите: ручная смена модели и `[SerializeField]` не затираются после recompile).
- `s_batchExportDepth` — пресетный пакетный экспорт без побочных OnEnable.

### Раскладка

- Область карты: `GUILayoutUtility.GetRect(position.width, 120f, ExpandWidth(true), ExpandHeight(true))` — **не** `Mathf.Max(120, position.height)` (регресс 16C: иначе rect = высота окна, Fit/тултип ломались). **16C-fix:** исправлено.
- Скриншот после fix: `viewer_b16_export1.png` (720×520, `CityBake_export(1)`, Fit, тултип внизу view).
- Fit выполняется на **`EventType.Repaint`** после `RequestFit()`.

### Скриншоты (Editor, `DOC/reports/img/`)

| Файл | Содержание |
|------|------------|
| `viewer_b16_export1.png` | `CityBake_export(1)`: поле модели — `CityModel_export(1)`, блок пресетов map скрыт, переходы соответствуют export-модели |
| `viewer_b16_map.png` | `CityBake_map`: пресеты map видны, регресс раскладки |

### Ручная модель после recompile

После правки OnEnable: назначить модель вручную в ObjectField → перекомпиляция → то же значение в поле (не перезаписывается автоподбором, пока bake тот же).

---

## 16C — единая раскраска через Core `LayerComposer`

### Файлы

- `LayerViewerComposition.cs` — маппинг слоёв/оверлеев, `FillLayerPixels` / `SamplePixel` через `LayerComposer.Compose`.
- `LayersViewerWindow.cs` — превью, кроп, отчётные PNG без дублирующих hex в окне.
- `ExportLayersPngMenu.cs` — экспорт raster только через `LayerComposer`.

### Намеренное изменение (ADR-005 §4)

Слои **Components Pedestrian / Zombie**: заливка **#202020** + hash по component id, **без** наложения оверлеев (оверлеи только для Access / Flags / BuildingId через composer).

### Данные bake перед перегенерацией PNG

`CityBake_map` (Editor, без изменения данных):

- `dataHash=0x060F15F16A92530C`
- `accessHash=0x7EB6425EF2B7EC93`

(Локальная правка CRLF в `CityBake_map.asset` в git не коммитится.)

### Сравнение Flags: legacy `ColorForFlags` (меню `origin/main`) vs `LayerComposer`

Проверка **не** через PNG в git (мог быть с другого bake), скрипт `AgentScripts/Task016C_FlagsClassify.cs` (не в репозитории), текущий `CityBake_map`:

| Группа | Условие | Счётчик |
|--------|---------|---------|
| **(a)** | бит Tram | **6359** |
| **(b)** | бит Bridge, \|ΔR/G/B\| ≤ 1 (legacy `Tint` vs Core `Blend`) | **0** |
| **(c)** | остальное | **0** |

**(c) пусто** — расхождение только Tram (в старом меню не было ветки Tram; Core — ADR-004). Bridge-округление на map совпадает побайтно с legacy `Tint`.

### Raster PNG vs `origin/main` (справочно)

| Файл | Результат |
|------|-----------|
| `raster_buildings.png` | **Попиксельно идентичен** |
| `raster_flags.png` | **1786** пикселей vs старый PNG в git (ожидаемо: Tram в Core); смысловой критерий — таблица выше |

### `ExportReportImages`

`WriteScaledLayer` / `WriteLegacyCrop` переведены на **`FillLayerPixels`** (16C-fix); `SamplePixel` — только точечные клетки в UI.

### Пять контрольных клеток (`Task016C_SampleCells`, overlay=None)

| (i,j) | access | flags | a | f |
|-------|--------|-------|---|---|
| (88,49) | #40C080 | #101010 | 2 | 0x0000 |
| (200,100) | #202020 | #3A3A3A | 0 | 0x0008 |
| (340,200) | #40C080 | #101010 | 2 | 0x0000 |
| (120,300) | #40C080 | #101010 | 2 | 0x0000 |
| (400,150) | #40C080 | #3FA34D | 2 | 0x0080 |

### Прочее

- `git grep` hex-палитр в `Assets/_Project/Scripts/Editor/City` после рефактора — только `#202020` (пустая component-клетка).
- `LayerComposerTests` (EditMode): все **Passed** — покрывают Core, не UI окна.

---

## 16D1 — экспорт Native, каталог `Exports/`

### Реализация

- `LayerExporter.cs` — каталог `Exports/{bakeName}/`, имена ADR-005 §5, Native (`native{N}px`), `SetPixels32`, строка Console с `scale`/`offset`/хэшами.
- Кнопки: **Export current**, **Export all layers**, **Export visible area**; кроп-панель → `Exports/` (пресеты TASK-005 через `ExportTaskPresets` по-прежнему в `DOC/reports/img`).
- Лимит **4096** px: неактивные кнопки + `HelpBox` (полный слой / видимая область / кроп).
- `ExportReportImages` / кроп: `FillLayerPixels`, без `SetPixel` в цикле.
- `.gitignore`: `/Exports/`.

### CityBake_map, Native, px/cell=4

«Export all layers» → 5 PNG в `Exports/CityBake_map/`, **2720×1936** px:

- `access_railroad-crosswalk-tram-bridge_native4px.png`
- `flags_railroad-crosswalk-tram-bridge_native4px.png`
- `buildingid_railroad-crosswalk-tram-bridge_native4px.png`
- `components_pedestrian_native4px.png`
- `components_zombie_native4px.png`

`git check-ignore` для файлов в `Exports/` — **да**; `git status` не показывает экспорт. Wall time export all map: **~2,6 s** (Editor).

### CityBake_export(1) (замеры)

- Полный Native при **px/cell=8**: 26592×34384 → кнопки full/all **заблокированы**, `HelpBox` (ожидаемо).
- `AccessConnectivity.Analyze` на export(1): **Ped ~9,9 s**, **Zom ~5,2 s**; full Native 8 px/cell **26592×34384** → blocked (Editor, 2025-12-03).

## 16D2 — Size, Square canvas, Resample

### UI

- **Size** 64…4096 (по умолчанию **4096**) или **Native**; **Square canvas** (по умолчанию вкл.); **Resample** Nearest / Average.
- `HelpBox` для Average на Flags / BuildingId / Components*.
- Блокировка **только в режиме Native** (>4096 px); пресеты всегда ≤4096.

### Код

`LayerExportResampler.cs` — Nearest (центр пикселя) и Average (box в sRGB-байтах), квадратный холст с прозрачными полями, `offset` в Console.

### CityBake_export(1), Size=4096, Square, Nearest

«Export all layers» → 5× **4096×4096** RGBA в `Exports/CityBake_export(1)/`:

| Файл | Размер |
|------|--------|
| `access_*_4096.png` | 4096×4096 |
| `flags_*_4096.png` | 4096×4096 |
| `buildingid_*_4096.png` | 4096×4096 |
| `components_pedestrian_4096.png` | 4096×4096 |
| `components_zombie_4096.png` | 4096×4096 |

Пример Console: `scale=0.5246 offset=(464.0,0.0) px` (вписывание 3324×4298, длинная сторона = N). Wall **~30 s** (Editor).

### Регресс

- **Native** полного слоя export(1) по-прежнему недоступен при px/cell=8.
- **map**: Native 4 px/cell и пресеты работают (16D1 + 16D2).

---

## 16D2-fix — ответ на опровержение (локально, до 16E)

### Исправления в коде

| Пункт ревью | Изменение |
|-------------|-----------|
| **1. Ориентация PNG** | Убран `VerticalFlipInPlace` в `ExportLayerRegion` / `WritePngFromGridColors`. Порядок строк совпадает с `FillLayerPixels` и `SetPixels32`: **первая строка PNG (верх вьювера) = север (j=0)**. Окно по-прежнему рисует с Y-flip; файл — как ADR-005 §4 (север вверху PNG). |
| **2. Average при upscale** | В `LayerExportResampler.Render`: при `contentW > cellW \|\| contentH > cellH` режим Average → Nearest. |
| **3. Кроп / пресеты отчётов** | `WriteCropPng` / `ExportTaskPresets` → `NativeCropSettings(pxPerCell)` и `settingsOverride`; пресеты отчётов — native, не Size 4096 + square. |

### Проверки (Editor, после перегенерации `*_4096.png`)

| Проверка | Результат |
|----------|-----------|
| Север / юг, col≈1193, оверлеи как в окне | `pngRow0 #202020` (north j=0), `pngRowLast #40C080` (south); `row0IsNorth=True`, `rowLastIsSouth=True` |
| Клетка → пиксель, Size=4096, square, `scale=0.5246`, `offset=(464,0)` | `(1662,2149)→(2048,2048) #202020`; `(100,100)→(559,95) #40C080`; `(765,0)→(1193,0) #202020`; `(2000,4000)→(2370,3812) #40C080` |
| Average upscale 3×2→64×43 | `diffPixels=0` (vs Nearest) |
| Кроп в `DOC/reports/img` при Size=4096 в UI | `_test_crop_native_check.png` **400×400** (native px/cell), не 4096² |
| Export all export(1), 4096 | Wall **~16,6 s** (Console) |
| `CityBake_map`, access, square **выкл**, Nearest | `access_64.png` **64×46**; `access_512.png` **512×364**; `access_2048.png` **2048×1458** (`Exports/CityBake_map/`) |

Размеры map: сетка **680×484** (ширина ≥ высоты) → длинная сторона пресета по **ширине** (`ComputeContentSize`), не 49×64 из расчёта для «высокого» bake.

### Скриншот

| Файл | Содержание |
|------|------------|
| `viewer_b16_average_buildingid.png` | Слой BuildingId, Resample **Average**, HelpBox §5.1 |

### Коммит (ожидается)

`[TASK-016/16D2-fix]` — только C#; `REPORT-016` и PNG в git по-прежнему в **16E**.

---

## Вердикт по 16D2 (ревью, не исполнитель)

- Дата: 2026-12-03
- Ревизия: `a2fd866` `[TASK-016/16D2]`
- Проверка: код + `Exports/CityBake_export(1)/*_4096.png` + Editor `script_eval` (Unity 6000.5.9f1) + кадр `DOC/reports/img/viewer_b16_export1.png`
- **Вердикт: опровергнуть.** К следующему подшагу не переходить. Исправления — отдельным `[TASK-016/fix]`.

### Что сходится с ADR-005 §5.1

| Проверка | Результат |
|----------|-----------|
| Пять PNG, имена §5 | `access/flags/buildingid` с суффиксом `railroad-crosswalk-tram-bridge`, `components_*` без оверлеев, тег `_4096` |
| Сторона файла | `access_…_4096.png` — IHDR **4096×4096**, RGBA8. Остальные четыре пишет тот же `WritePng` |
| Квадрат и поля | content **3168×4096**, `offset=(464, 0)`, левое и правое поле по **464** px, альфа **0**. Вертикальных полей нет: длинная сторона — высота |
| `scale` | `3324 × 0,5 / 3168 = 0,5246212`, в Console `G4` → `0.5246`. Совпадает со строкой рапорта |
| Nearest, цвет клетки | По `scale=0.5246` и `offset` клетка попадает в пиксель того же цвета: `(1662,2149)→(2048,2048) #202020`; `(100,100)→(559,95) #40C080`; `(765,0)→(1193,0) #202020`; `(2000,4000)→(2370,3812) #40C080` |
| Nearest, новые цвета | Слой Access с этими оверлеями: **10** цветов в сетке. `Render` 512×512 Nearest: **8** непрозрачных, **0** новых, 59392 прозрачных. Потолок «палитра + прозрачный» не превышен |
| Размеры без квадрата (расчёт `ComputeContentSize`, файлов 64/512/2048 на диске нет) | 64 → **49×64**; 512 → **396×512**; 2048 → **1584×2048**. Длинная сторона = N |
| Native >4096 | Блокировка только при `Native` (`GetFullLayerExportBlockReason`). Текст HelpBox называет стороны и лимит 4096 |
| Подсказка Average | HelpBox есть для Flags, BuildingId, ComponentsPedestrian, ComponentsZombie. Кадра в рапорте нет |

### Почему не принято

1. **PNG перевёрнут относительно окна.** Окно рисует карту с `ScaleAroundPivot(1, −1)` (`DrawMap`). В файле строка `j = 0` (север, ADR-005 §4: север вверху PNG) лежит на **нижней** кромке: клетка `(765, 0)` = `#202020`, юг той же колонки = `#40C080` стоит на **верхней** кромке. Срез чернил верхних/нижних 1/6 кадра `viewer_b16_export1.png` против PNG: верх окна `meanX=0,171` совпал с **низом** PNG `0,175`; низ окна `0,734` совпал с **верхом** PNG `0,733`. Критерий 16D2.1 («`access_4096.png` визуально совпадает с окном») не выполнен. `SetPixels32` в `LayerExporter.WritePng` кладёт индекс `0` в низ текстуры, ресемплер этот порядок не переворачивает.

2. **`Average` при увеличении не равен `Nearest`.** ADR-005 §5.1: если N больше слоя, Average эквивалентен Nearest. Сетка 3×2, Size 64, Square выключен: оба режима дают 64×43, различаются **148 / 2752** пикселей. `ResampleAverage` усредняет все клетки, пересекающие пиксель, в том числе на границе клетки при увеличении. Для `CityBake_map` (680×484) пресеты 1024…4096 попадают в этот случай.

3. **Кроп и пресеты отчётов идут через Size, а не через px/cell.** В 16D1 `WriteCropPng` звал Native `px/cell`. Сейчас он зовёт `ExportLayerRegionToFile` → `GetExportSizeSettings()`. По умолчанию Native выключен, Size = 4096, Square включён. `GetCropExportBlockReason` при выключенном Native сразу возвращает `null` и лимит 4096 для кропа не проверяет. `ExportTaskPresets` создаёт окно с этими умолчаниями и пишет в `DOC/reports/img` квадрат 4096 с полями под прежним именем (`crop_panke_osloer.png` и т.д.). Ползунок px/cell и суффикс `_ {px}px` в имени кропа при этом описывают другой размер. ADR-005 §5.1: список Size общий для трёх кнопок §5; кроп остаётся на том же коде записи, каталог отчётов и ограничение 4096 сохраняются.

4. **Самоприёмка в рапорте не закрывает критерии 2, 4, 5, 6.** Нет файлов 64/512/2048, нет трёх клеток с пересчётом `scale`/`offset`, нет кадра подсказки Average. Цифра ~30 с для «Export all layers» не подкреплена строкой Console. Файлы 4096×4096 и поля проверены ревью отдельно и сами по себе недостаточны.

### Что исправить

- Север в PNG — верх, как в окне (критерий 1 и ADR-005 §4). После переворота `offset` остаётся смещением левого нижнего угла карты на холсте.
- При увеличении Average копирует клетку центра пикселя, без смешивания соседей.
- «Export crop» и `ExportTaskPresets` снова пишут Native `px/cell` (с лимитом 4096 и прежним смыслом имён). Size / Square / Resample — у трёх кнопок §5.
- В рапорт дописать прогон 64, 512, 2048 (квадрат и без, оба Resample), три клетки с пересчётом и кадр HelpBox на BuildingId.

---

## Вердикт по 16D2-fix (ревью, не исполнитель)

- Дата: 2026-12-03
- Ревизия: `61b120d` `[TASK-016/16D2-fix]`
- Проверка: diff коммита, PNG `Exports/CityBake_export(1)/access_…_4096.png` (mtime 08:24:08), `Exports/CityBake_map/access_{64,512,2048}.png`, Editor `script_eval`, кадр открытого окна City Layers
- **Вердикт: опровергнуть.** 16E не начинать.

---

## 16D2-fix2 — ответ на опровержение 61b120d (локально)

### Изменения

| Пункт | Решение |
|-------|---------|
| Север вверху PNG | После `Render` — `FlipRasterNorthUpInPlace`: переворот **только** строк растра (по `offsetY`/`contentH` на квадратном холсте), боковые поля не трогаем. Связка: **PIL y=0** = `GetPixel(y=h-1)` (`EncodeToPNG`). `WritePngFromGridColors` — полный `VerticalFlipInPlace`. |
| Лимит кропа 4096 | `GetCropExportBlockReason` всегда вызывает `TryGetNativePixelSize(cellW, cellH, pxPerCell)` (не зависит от переключателя Size). |
| Мигание карты | `_lastMapViewRect` обновляется только на `EventType.Repaint` (не на Layout `(0,0,1,1)`). |

### Проверки

| Проверка | Результат |
|----------|-----------|
| PIL col 1193, `access_*_4096.png` | **y=0 `#202020`** (север), **y=h-1 `#40C080`** (юг) |
| Orient+overlay | `topIsNorth=True`, `bottomIsSouth=True` |
| Кроп export(1) full @8 px/cell при Size выкл. | HelpBox / блокировка (сторона >4096) |

Коммит: `[TASK-016/16D2-fix2]` (только C#).

---

## 16D2-fix3 — полоса flip и меню raster (локально)

### Изменения

| Пункт | Решение |
|-------|---------|
| Сдвиг flip на ±1 px | `Render` отдаёт `contentW`/`contentH`; `FlipRasterNorthUpInPlace` переворачивает **`[destY, destY+contentH)`**, не `h−2·offsetY`. |
| `ExportLayersPngMenu` | `WritePngFromGridColors` снова **без** north-up flip (как принятые `raster_*.png` в отчётах). Flip только у экспорта §5 → `Exports/`. |

### Проверки

| Проверка | Результат |
|----------|-----------|
| `CityBake_map`, square 4096, offset `(0,590)` | PIL x=2048: **y=0** α=0 (верхнее поле), **y=591** `#40C080` (север контента), **y=3505** `#202020` (юг), **y=4095** α=0 |
| `CityBake_export(1)` access 4096 | PIL y=0 `#202020`, y=h−1 `#40C080` (без сдвига, поля по X) |

Коммит: `[TASK-016/16D2-fix3]`.

### Закрыто (история 61b120d)

| Пункт | Результат |
|-------|-----------|
| Average при увеличении | `contentW > cellW \|\| contentH > cellH` → Nearest. Повтор: сетка 3×2, Size 64, square выкл., **diffPixels=0**, файл 64×43 |
| Кроп не берёт Size 4096 | `WriteCropPng` передаёт `NativeCropSettings(pxPerCell)`. Пресеты отчётов идут тем же путём |
| Размеры map, square выкл. | `access_64.png` **64×46**, `access_512.png` **512×364**, `access_2048.png` **2048×1458** (сетка 680×484, длинная сторона — ширина) |
| Подсказка Average | Текст HelpBox на кадре `viewer_b16_average_buildingid.png` совпадает с кодом |

### Не закрыто

1. **Север в PNG по-прежнему внизу.** `61b120d` не меняет порядок строк экспорта слоёв: `ExportLayerRegion` пишет через `WritePng` → `SetPixels32`. `WritePngFromGridColors` — обёртка без переворота; комментарий «первая строка PNG = j=0» неверен. `GetPixels32`: y=0 — низ картинки. Текущий `access_…_4096.png`, колонка 1193: **низ `#202020` = север (j=0)**, **верх `#40C080` = юг**. Это тот же результат, что у `a2fd866`. Таблица «`(765,0)→(1193,0)` = верхняя кромка» читает y=0 как верх. Критерий 16D2.1 не выполнен. Нужен переворот только пикселей карты (поля остаются прозрачными), чтобы верх файла совпал с верхом окна.

2. **Лимит 4096 на кроп выключен вместе с Native.** `GetCropExportBlockReason` при `_exportUseNativeSize == false` сразу возвращает `null`, а экспорт кропа всё равно идёт в Native `px/cell`. В режиме по умолчанию (Size 4096, Native выкл.) кроп больше 4096 по стороне не блокируется. Проверку лимита считать от `px/cell` кропа, не от переключателя Size.

3. **Карта в окне гаснет при движении курсора.** Сейчас в открытом окне: bake `CityBake_export(1)` **3324×4298**, текстура превью **680×484**, `_lastMapViewRect = (0, 0, 1, 1)`, кадр — пустая область под панелью. `OnGUI` пишет в `_lastMapViewRect` результат `GetRect` на каждом событии. На `EventType.Layout` этот вызов возвращает фиктивный `(0, 0, 1, 1)`. Следующий Repaint видит его в `GetVisibleAreaExportBlockReason` и добавляет HelpBox «видимая область пуста», которого не было на Layout. Набор контролов Layout и Repaint расходится, карта клипится. `Repaint()` на каждый `MouseMove` делает мигание непрерывным, пока курсор над окном. В `_lastMapViewRect` писать только не-Layout прямоугольник (фактически Repaint) и тем же значением пользоваться и на Layout, и на Repaint. После правки — Reload, чтобы текстура снова совпала с bake.

Раздел «Не закрыто» выше — вердикт по `61b120d`. По `2ea0e97` он не действует.

---

## Вердикт по 16D2-fix2 (ревью, не исполнитель)

- Дата: 2026-12-03
- Ревизия: `2ea0e97` `[TASK-016/16D2-fix2]`
- Проверка: diff, Pillow по файлу PNG (не `GetPixel`), `FlipRasterNorthUpInPlace` на синтетике map→4096, окно City Layers после четырёх `MouseMove`
- **Вердикт: опровергнуть.** Три прошлых замечания закрыты. Новый дефект в перевороте полосы. 16E не начинать.

### Закрыто в 2ea0e97

| Пункт | Проверка |
|-------|----------|
| Север на `export(1)`, Size 4096, square | Pillow, колонка 1193: **y=0 `#202020` (север)**, **y=4095 `#40C080` (юг)**. Боковое поле x=10: альфа **0**. Здесь `offsetY=0`, полоса на всю высоту, сдвиг не проявляется |
| Лимит кропа | `GetCropExportBlockReason(3324, 4298, 8)` при Size не Native: `26592×34384` превышает 4096 |
| Мигание | Текстура **3324×4298**. `_lastMapViewRect` после движений мыши стабилен: `(0, 237, 1188.8×397)`. `GetVisibleAreaExportBlockReason` = null, HelpBox пустой области не вставляется. Карта в окне видна |

### Не закрыто

`FlipRasterNorthUpInPlace` восстанавливает высоту карты как `h - 2*offsetY`. Если `(fileH - contentH)` нечётное, нижнее поле на 1 px больше верхнего, и в переворот попадает лишняя прозрачная строка.

`CityBake_map` 680×484, Size **4096**, Square (это умолчание UI): content **4096×2915**, `destY=590`, нижнее поле **591**. После вызова функции: северная строка на y=**3505** (уже поле), юг на y=**591**, в старой полосе **1** прозрачный пиксель, в полях **1** пиксель карты. Та же ошибка на пресетах **128** и **1024**. Пресеты 64, 256, 512, 2048 для map по ширине чётные — сходятся. `export(1)` (высокая сетка, `offsetY=0`) не задет.

Полосу брать из фактических `destY` и `contentH` ресемплера, не из `h - 2*offsetY`.

Отдельно, до 16E: `WritePngFromGridColors` делает полный flip, и `ExportLayersPngMenu` пишет через него. Принятые `raster_buildings.png` / `raster_flags.png` собраны без этого flip. Повторный экспорт меню их перевернёт и сломает критерий 16C. Flip оставить на экспорте в `Exports/`, меню — в прежней ориентации.

Раздел «Не закрыто» выше — вердикт по `2ea0e97`. По `961663b` он не действует.

---

## Вердикт по 16D2-fix3 (ревью, не исполнитель)

- Дата: 2026-12-03
- Ревизия: `961663b` `[TASK-016/16D2-fix3]`, есть в `origin/task/016-layers-viewer-export`
- **Вердикт: принять.** 16E можно начинать.

Повтор через `Render` + `FlipRasterNorthUpInPlace` на `CityBake_map`, Access, square 4096: content **4096×2915**, offset **(0, 590)**. В координатах файла (верх = PIL y=0):

| y | пиксель x=2048 | ожидание |
|---|----------------|----------|
| 0 | α=0 | верхнее поле |
| 591 | `#40C080` | север, совпал с клеткой сетки |
| 3505 | `#202020` | юг, совпал с клеткой сетки |
| 4095 | α=0 | нижнее поле |

В полях чернил нет, внутри полосы прозрачных пикселей нет.

`export(1)` `access_…_4096.png`: y=0 `#202020`, y=4095 `#40C080`, боковое поле α=0.

`WritePngFromGridColors` снова пишет массив как есть, без flip. Меню raster этот путь не переворачивает. В коммите только ресемплер и экспортёр; кроп, мигание и Average не менялись.

---

## 16E — кадры и закрытие TASK-016

### Среда

| Параметр | Значение |
|----------|----------|
| Unity | **6000.5.9f1** (Editor, 2025-12-03) |
| Агент / рапорт | **Composer 2.5** |
| Ветка | `task/016-layers-viewer-export` |
| Head (16D закрыт) | `961663b` `[TASK-016/16D2-fix3]` |

### Коммиты в `origin`

`883351e` 16A → `9e037d1` 16B → `5e82fe5` 16C → `077d915` 16C-fix → `792cba1` 16D1 → `a2fd866` 16D2 → `61b120d` 16D2-fix → `2ea0e97` 16D2-fix2 → `961663b` 16D2-fix3 → **`[TASK-016/16E]`** (рапорт и кадры).

### Скриншоты (`DOC/reports/img/`)

| Файл | Содержание |
|------|------------|
| `viewer_export1_fit.png` | `CityBake_export(1)`, слой **Access**, оверлеи по умолчанию, **Fit** — вся карта |
| `viewer_export1_flags.png` | `CityBake_export(1)`, слой **Flags**, Fit |
| `viewer_map_regress.png` | `CityBake_map`, слой **Access**, панель кропа и экспорта видна |
| `viewer_b16_average_buildingid.png` | (16D2) BuildingId, Resample **Average**, HelpBox §5.1 |

Ранние кадры `viewer_b16_export1.png` / `viewer_b16_map.png` — те же сцены, снятые на 16B.

### EditMode-тесты

`LayerComposerTests` (5 кейсов) — **Passed** (Unity Test Framework, 2025-12-03).

### Итог 16D (после fix3)

- **Экспорт §5:** north-up в `Exports/`; полоса flip `[destY, destY+contentH)`; `export(1)` PIL y=0 север; map square 4096 — север на **y=591** (кромка контента), поля пустые.
- **Average upscale** → Nearest; **кроп** native px/cell, лимит 4096; **окно** — rect вида только на Repaint.
- **Raster-меню** — без north-up flip (`raster_buildings.png` / `raster_flags.png` не инвертируются).
- Пять `*_4096.png` в `Exports/CityBake_export(1)/` (в `.gitignore`); map `access_{64,512,2048}.png` без square — размеры в §16D2-fix.

### Definition of Done (самопроверка)

| # | Критерий | Статус |
|---|----------|--------|
| 1 | Причина пустого окна (16A); карта export(1) видна после Fit | Рапорт §16A; кадр `viewer_export1_fit.png` |
| 2 | Состояние окна / bake / модель | §16A–16B |
| 3 | Палитры в Core; `git grep` hex в Editor/City | §16C; grep пуст |
| 4 | Экспорт 4096, пресеты, Resample | §16D–16D2-fix3 |
| 5 | Меню отчётов → `DOC/reports/img`; raster регресс | §16C; flip меню откатан в fix3 |
| 6 | Core/runtime/scene без лишнего diff; тесты; ветка в origin | Только Editor/City + `.gitignore`; тесты зелёные; push |

**TASK-016 закрыт исполнителем.** Приёмка — по этому рапорту и ветке в `origin`.

---

## Вердикт архитектора по TASK-016

- Дата: 2026-12-11
- Ветка: `task/016-layers-viewer-export`, 16E — `dd7fbd8` (в `origin`)
- **Вердикт: принять.** В `main` не влито.

DoD 1–6 закрыты: причина пустого окна в §16A, кадры `viewer_export1_fit.png`, `viewer_export1_flags.png`, `viewer_map_regress.png`, палитры только в Core, пять PNG 4096 в `Exports/` (не в git), `raster_buildings.png` без изменений, `raster_flags.png` изменён, Core/сцены/тесты не тронуты. `LayerComposerTests` — 5/5 Passed (повтор при приёмке).

На `viewer_map_regress.png` bake — `CityBake_map`, пресеты map видны, в поле модели остался `CityModel_export(1)`. Смена bake через ObjectField вызывает `TryAssignModelFromBake`. Кадр не доказывает автоподбор, критерий панели кропа выполнен.

### После приёмки: клип карты

`DrawMap` больше не отражает текстуру через `GUI.matrix`. Карта рисуется в `GUI.BeginClip` по прямоугольнику под панелями; север — UV-flip (`Rect(0, 1, 1, -1)`). При сдвиге `pan = (-800, -600)` панели остаются свободными. `PLAN.md` п. 48–49, ADR-005 §3 п. 4.