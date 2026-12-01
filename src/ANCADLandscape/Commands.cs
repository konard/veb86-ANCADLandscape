using System;
using System.Globalization;
using ANCADLandscape.Core;
using ANCADLandscape.Extractors;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using AcApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;

// Явно указываем класс команд — AutoCAD не будет сканировать остальные типы сборки при NETLOAD.
[assembly: CommandClass(typeof(ANCADLandscape.Commands))]

namespace ANCADLandscape
{
    /// <summary>
    /// Регистрация команд плагина и диалог с пользователем через командную строку AutoCAD.
    /// Новые команды (например, построение продольного профиля по SubDMesh) добавляются в этот класс.
    /// </summary>
    public class Commands
    {
        /// <summary>Группа команд плагина.</summary>
        private const string CommandGroup = "ANCADLandscape";

        /// <summary>Последняя введённая максимальная длина ребра — предлагается по умолчанию при следующем запуске.</summary>
        private static double _lastMaxEdgeLength;

        /// <summary>
        /// Команда BUILDTIN: построение TIN-поверхности (SubDMesh) по высотным отметкам (TEXT, MTEXT).
        /// Поддерживает предварительный выбор объектов (PICKFIRST).
        /// </summary>
        [CommandMethod(CommandGroup, "BUILDTIN", CommandFlags.Modal | CommandFlags.UsePickSet)]
        public void BuildTin()
        {
            Document document = AcApplication.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            Editor editor = document.Editor;

            try
            {
                RunBuildTin(document);
            }
            catch (TinBuildException ex)
            {
                editor.WriteMessage("\nBUILDTIN: {0}", ex.Message);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                // Ошибки API AutoCAD (например, отказ SubDMesh принять геометрию) не должны «ронять» команду.
                editor.WriteMessage("\nBUILDTIN: ошибка AutoCAD ({0}): {1}", ex.ErrorStatus, ex.Message);
            }
            catch (System.Exception ex)
            {
                editor.WriteMessage("\nBUILDTIN: непредвиденная ошибка: {0}", ex.Message);
            }
        }

        /// <summary>Основной сценарий команды BUILDTIN.</summary>
        private static void RunBuildTin(Document document)
        {
            Editor editor = document.Editor;
            Database database = document.Database;
            PointExtractorRegistry registry = PointExtractorRegistry.CreateDefault();

            // 1. Выбор объектов.
            var selectionOptions = new PromptSelectionOptions
            {
                MessageForAdding = "\nВыберите тексты с высотными отметками (TEXT, MTEXT): ",
                MessageForRemoval = "\nУдалите объекты из набора: ",
            };

            PromptSelectionResult selection = editor.GetSelection(selectionOptions, registry.CreateSelectionFilter());
            if (selection.Status != PromptStatus.OK)
            {
                WriteCancelled(editor, selection.Status, "не выбрано ни одного текста с отметкой");
                return;
            }

            // 2. Извлечение точек из выбранных объектов.
            PointExtractionResult extraction;
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                extraction = registry.Extract(transaction, selection.Value.GetObjectIds());
                transaction.Commit();
            }

            int duplicateCount;
            var uniquePoints = TinSurfaceBuilder.Deduplicate(extraction.Points, out duplicateCount);

            editor.WriteMessage(
                "\nРаспознано точек: {0}; пропущено некорректных текстов: {1}; дубликатов в плане: {2}; уникальных точек: {3}.",
                extraction.Points.Count,
                extraction.InvalidCount,
                duplicateCount,
                uniquePoints.Count);

            // 3. Проверка количества точек.
            if (uniquePoints.Count < TinSurfaceBuilder.MinimumPointCount)
            {
                editor.WriteMessage(
                    "\nПредупреждение: для построения поверхности нужно не менее {0} уникальных точек. Команда прервана.",
                    TinSurfaceBuilder.MinimumPointCount);
                return;
            }

            // 4. Запрос максимальной длины ребра треугольника.
            var lengthOptions = new PromptDoubleOptions("\nУкажите максимальную длину ребра треугольника (0 — без ограничения)")
            {
                AllowNegative = false,
                AllowZero = true,
                AllowNone = true,
                DefaultValue = _lastMaxEdgeLength,
                UseDefaultValue = true,
            };

            PromptDoubleResult lengthResult = editor.GetDouble(lengthOptions);
            double maxEdgeLength;
            if (lengthResult.Status == PromptStatus.OK)
            {
                maxEdgeLength = lengthResult.Value;
            }
            else if (lengthResult.Status == PromptStatus.None)
            {
                // Нажат Enter без ввода — используем значение по умолчанию.
                maxEdgeLength = _lastMaxEdgeLength;
            }
            else
            {
                WriteCancelled(editor, lengthResult.Status, "максимальная длина ребра не указана");
                return;
            }

            _lastMaxEdgeLength = maxEdgeLength;

            // 5. Триангуляция и фильтрация длинных рёбер.
            TinMeshData meshData = TinSurfaceBuilder.Triangulate(uniquePoints, maxEdgeLength);
            if (meshData.TriangleCount == 0)
            {
                editor.WriteMessage(
                    "\nПредупреждение: после фильтрации не осталось ни одного треугольника (отброшено длинных граней: {0}). " +
                    "Увеличьте максимальную длину ребра. Поверхность не построена.",
                    meshData.FilteredLongEdgeTriangleCount);
                return;
            }

            // 6. Построение SubDMesh в текущем пространстве.
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                TinSurfaceBuilder.CreateSubDMesh(transaction, database, meshData);
                transaction.Commit();
            }

            // 7. Итоговый отчёт.
            editor.WriteMessage("\n--- BUILDTIN: поверхность построена ---");
            editor.WriteMessage("\nРаспознано точек: {0}", extraction.Points.Count);
            editor.WriteMessage("\nПропущено некорректных текстов: {0}", extraction.InvalidCount);
            if (extraction.UnsupportedCount > 0)
            {
                editor.WriteMessage("\nПропущено объектов неподдерживаемого типа: {0}", extraction.UnsupportedCount);
            }

            editor.WriteMessage("\nДубликатов в плане (отброшено): {0}", duplicateCount);
            editor.WriteMessage("\nВершин в поверхности: {0}", meshData.Vertices.Count);
            editor.WriteMessage("\nПостроено треугольников: {0}", meshData.TriangleCount);
            editor.WriteMessage(
                "\nОтфильтровано длинных граней: {0} (максимальная длина ребра: {1})",
                meshData.FilteredLongEdgeTriangleCount,
                maxEdgeLength > 0.0 ? maxEdgeLength.ToString("0.###", CultureInfo.InvariantCulture) : "без ограничения");
            if (meshData.DegenerateTriangleCount > 0)
            {
                editor.WriteMessage("\nОтброшено вырожденных треугольников: {0}", meshData.DegenerateTriangleCount);
            }

            if (meshData.RemovedUnusedVertexCount > 0)
            {
                editor.WriteMessage("\nУдалено «висячих» вершин: {0}", meshData.RemovedUnusedVertexCount);
            }

            editor.WriteMessage("\n");
        }

        /// <summary>Сообщение об отмене ввода пользователем (Esc) или о неуспешном запросе.</summary>
        /// <param name="editor">Редактор документа.</param>
        /// <param name="status">Статус запроса.</param>
        /// <param name="reason">Пояснение для случаев, отличных от отмены (Esc).</param>
        private static void WriteCancelled(Editor editor, PromptStatus status, string reason)
        {
            if (status == PromptStatus.Cancel)
            {
                editor.WriteMessage("\nBUILDTIN: команда отменена пользователем.");
            }
            else
            {
                editor.WriteMessage("\nBUILDTIN: {0} ({1}). Команда прервана.", reason, status);
            }
        }
    }
}
