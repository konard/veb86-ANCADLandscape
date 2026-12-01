# ANCADLandscape
Autocad/Nanocad работа с рельефом. Построитель профиля

.NET-плагин для **AutoCAD 2020–2024**: построение триангулированной цифровой модели рельефа (TIN)
в виде нативного объекта **SubDMesh** по высотным отметкам (тексты `TEXT` / `MTEXT`) в чертеже.
Взаимодействие с пользователем — только через командную строку AutoCAD (без ленты, панелей и палитр).

## Возможности (команда `BUILDTIN`)

1. Выбор объектов в чертеже (поддерживается и предварительный выбор). Фильтр выбора пропускает только `TEXT` и `MTEXT`.
2. Извлечение точек:
   * **DBText** — X, Y из точки вставки: `Position` для выравнивания «Влево/по базовой линии»,
     `AlignmentPoint` — для остальных выравниваний (для «Вписанный»/«По ширине» — `Position`, начало базовой линии);
     Z — из `TextString`;
   * **MText** — X, Y из `Location`, Z — из `MText.Text` (текст без кодов форматирования).
   * Высота ищется регулярным выражением `[-+]?\d+(?:[.,]\d+)?` (дополнительно поддержан типографский минус «−»);
     разделитель — точка или запятая. Распознаются записи `+154.20`, `154,20 м`, `H=154.2` и т.п.
     Тексты без числа пропускаются и подсчитываются.
3. Дедупликация точек в плане по (X, Y), округлённым до 4 знаков после запятой. Если уникальных точек меньше 3 —
   предупреждение и прерывание команды.
4. Запрос максимальной длины ребра треугольника (`0` — без ограничения; по умолчанию предлагается последнее введённое значение).
5. Триангуляция Делоне по (X, Y) с сохранением Z через [DelaunatorSharp](https://github.com/nol1fe/delaunator-sharp).
   Треугольник отбрасывается, если хотя бы одна его сторона в плане длиннее заданного лимита —
   это убирает ложные «перемычки» на вогнутых участках и при коридорной съёмке.
   Вершины, не вошедшие ни в один треугольник после фильтрации («висячие»), удаляются из сетки.
6. Создание `SubDMesh` с уровнем сглаживания 0 (плоские грани) в текущем пространстве (`CurrentSpaceId`).
7. Отчёт в командной строке: распознано точек, пропущено некорректных текстов, построено треугольников,
   отфильтровано длинных граней (а также дубликаты, вырожденные треугольники и удалённые «висячие» вершины).

Отмена ввода (Esc) на любом этапе корректно завершает команду без необработанных исключений.

## Структура проекта

```
ANCADLandscape.sln
src/ANCADLandscape/
  ANCADLandscape.csproj              SDK-style проект, net48, x64; пакеты AutoCAD.NET 23.1.0 и Delaunator (DelaunatorSharp)
  Commands.cs                        команда [CommandMethod("BUILDTIN")], диалог с пользователем через Editor
  TinSurfaceBuilder.cs               дедупликация, вызов DelaunatorSharp, фильтрация треугольников по длине ребра
  TinSurfaceBuilder.SubDMesh.cs      генерация SubDMesh (часть того же partial-класса, зависящая от API AutoCAD)
  Core/
    SurveyPoint.cs                   точка (X, Y, Z)
    TinMeshData.cs                   результат триангуляции и статистика
    TinBuildException.cs             ожидаемые ошибки построения (мало точек, точки на одной прямой)
  Extractors/
    IPointExtractor.cs               интерфейс стратегии извлечения точки из объекта
    DbTextPointExtractor.cs          стратегия для DBText (TEXT)
    MTextPointExtractor.cs           стратегия для MText (MTEXT)
    ElevationParser.cs               парсинг высоты из строки
    PointExtractorRegistry.cs        набор стратегий, фильтр выбора, обход выбранных объектов
tests/ANCADLandscape.Tests/          модульные тесты (xUnit) логики, не зависящей от AutoCAD
examples/                            тестовый чертёж с коридорной съёмкой и скрипт его генерации
installer_acad/PackageContents.xml   описание пакета ANCADLandscape.bundle для автозагрузки AutoCAD 2020–2024
installer_manual/                    INSTALL.md, install.cmd, uninstall.cmd — ручная установка в профиль пользователя
scripts/package-release.ps1          сборка архивов релиза в release/v<версия>/
scripts/test-release-package.ps1     проверка состава архивов (и, с ключом -RunInstall, установки/удаления)
.github/workflows/build.yml          CI: сборка, тесты, упаковка, проверка и публикация релиза
```

### Добавление нового типа объектов

Реализуйте `IPointExtractor` (например, `BlockAttributePointExtractor` для блоков с атрибутами или
`DbPointExtractor` для `DBPoint`) и добавьте экземпляр в `PointExtractorRegistry.CreateDefault()`.
Фильтр выбора объектов строится автоматически по свойству `DxfName` всех стратегий.

### Добавление новых команд

Новые команды (например, построение продольных профилей по созданной SubDMesh) добавляются методами
с атрибутом `[CommandMethod]` в класс `Commands`; вычислительная логика выносится в отдельные классы
по аналогии с `TinSurfaceBuilder`.

## Сборка

Требуется .NET SDK 6.0 или новее (или Visual Studio 2019/2022 с компонентом «.NET Framework 4.8 targeting pack»).
Ссылки на AutoCAD подключаются NuGet-пакетом `AutoCAD.NET` 23.1.0 (API AutoCAD 2020), поэтому установленный
AutoCAD для сборки не нужен.

```bash
dotnet build src/ANCADLandscape/ANCADLandscape.csproj -c Release
```

Результат — папка `src/ANCADLandscape/bin/Release/net48/`:

* `ANCADLandscape.dll` — плагин;
* `DelaunatorSharp.dll` — библиотека триангуляции (копируется при сборке, Copy Local = True).

Сборки AutoCAD (`accoremgd.dll`, `acdbmgd.dll`, `acmgd.dll`) в выходную папку **не копируются**
(Copy Local = False, `ExcludeAssets="runtime"`): при работе используются сборки установленного AutoCAD.

Тесты (не требуют AutoCAD, запускаются на любой ОС):

```bash
dotnet test tests/ANCADLandscape.Tests/ANCADLandscape.Tests.csproj
```

## Установка (AutoCAD 2020–2024)

### Ручная установка без инсталлятора (рекомендуется)

В каждом [выпуске](https://github.com/veb86/ANCADLandscape/releases) есть архив
`ANCADLandscape-manual-install-v<версия>.zip`. Он устанавливается **без прав администратора** — все файлы
размещаются только в профиле пользователя (`%APPDATA%`):

* AutoCAD 2020–2024 — `%APPDATA%\Autodesk\ApplicationPlugins\ANCADLandscape.bundle`, плагин загружается
  автоматически при запуске AutoCAD (механизм Autoloader, файл `PackageContents.xml`).

Порядок установки:

1. Закройте AutoCAD, скачайте архив и в свойствах файла установите флажок «Разблокировать».
2. Распакуйте архив и запустите `install.cmd` (или скопируйте папку `AppData` из архива в `%USERPROFILE%`
   с объединением папок).
3. Запустите AutoCAD и выполните команду `BUILDTIN`.

Удаление — `uninstall.cmd` из того же архива (или удаление папки
`%APPDATA%\Autodesk\ApplicationPlugins\ANCADLandscape.bundle`). Подробная инструкция —
[`installer_manual/INSTALL.md`](installer_manual/INSTALL.md) (она же лежит в архиве).

Структура архива:

```text
ANCADLandscape-manual-install-v<версия>.zip
├── INSTALL.md
├── install.cmd
├── uninstall.cmd
└── AppData/Roaming/Autodesk/ApplicationPlugins/ANCADLandscape.bundle/
    ├── PackageContents.xml
    └── Contents/AutoCAD2020-2024/
        ├── ANCADLandscape.dll
        └── DelaunatorSharp.dll
```

Архив `ANCADLandscape-AutoCAD2020-2024-v<версия>.zip` содержит только DLL — для подключения командой `NETLOAD`.

### Загрузка вручную командой NETLOAD

1. Скопируйте `ANCADLandscape.dll` и `DelaunatorSharp.dll` в одну папку (лучше — в доверенную, см. `TRUSTEDPATHS`;
   иначе AutoCAD покажет предупреждение безопасности при загрузке).
2. В AutoCAD выполните команду `NETLOAD` и выберите `ANCADLandscape.dll`.

## Запуск

Выполните команду `BUILDTIN`:

```
Команда: BUILDTIN
Выберите тексты с высотными отметками (TEXT, MTEXT): <рамкой выберите отметки> Enter
Распознано точек: 206; пропущено некорректных текстов: 3; дубликатов в плане: 1; уникальных точек: 205.
Укажите максимальную длину ребра треугольника (0 — без ограничения) <0>: 15
--- BUILDTIN: поверхность построена ---
Распознано точек: 206
Пропущено некорректных текстов: 3
Дубликатов в плане (отброшено): 1
Вершин в поверхности: 205
Построено треугольников: ...
Отфильтровано длинных граней: ... (максимальная длина ребра: 15)
```

Для проверки можно использовать чертёж [`examples/sample-survey-points.dxf`](examples/sample-survey-points.dxf):
205 отметок коридорной съёмки вдоль изогнутой оси (TEXT с разными выравниваниями и форматами записи, MTEXT
с форматированием), 3 текста без числа и 1 дубликат в плане. Без ограничения длины ребра на вогнутой стороне
коридора образуются длинные перемычки; с лимитом 15 они отбрасываются (это же проверяет тест `SampleSurveyTests` на точках из `examples/sample-survey-points.csv`).

## Выпуск релиза

Релизы собираются GitHub Actions ([`.github/workflows/build.yml`](.github/workflows/build.yml)) на Windows:
сборка плагина, модульные тесты, упаковка архивов (`scripts/package-release.ps1`) и их проверка
(`scripts/test-release-package.ps1 -RunInstall` — состав архивов, `PackageContents.xml`, контрольные суммы,
а также реальный запуск `install.cmd`/`uninstall.cmd` на временном `%APPDATA%`).

Чтобы выпустить новую версию:

1. Увеличьте `<Version>` в `src/ANCADLandscape/ANCADLandscape.csproj` (версия подставляется в
   `AppVersion` пакета `PackageContents.xml` и в имена архивов автоматически).
2. Если добавлены новые команды (`[CommandMethod]`), перечислите их в `<Commands>` файла
   `installer_acad/PackageContents.xml` — проверка релиза сверяет этот список с исходным кодом.
3. Влейте изменения в `main` — будет создан выпуск `v<версия>` с архивами
   `ANCADLandscape-manual-install-v<версия>.zip`, `ANCADLandscape-AutoCAD2020-2024-v<версия>.zip`
   и `release-manifest.txt` (SHA256). Если выпуск с такой версией уже существует, публикация пропускается.
   Выпуск также можно создать тегом `v<версия>` или ручным запуском workflow.

Локальная сборка архивов (нужен PowerShell 7):

```powershell
dotnet build src/ANCADLandscape/ANCADLandscape.csproj -c Release
./scripts/package-release.ps1          # версия берётся из ANCADLandscape.csproj
./scripts/test-release-package.ps1     # на Windows можно добавить -RunInstall
```

Результат — папка `release/v<версия>/`.
