using System;
using System.Collections.Generic;
using System.Linq;
using ANCADLandscape.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;

namespace ANCADLandscape.Extractors
{
    /// <summary>
    /// Набор стратегий извлечения точек. Перебирает выбранные объекты и для каждого
    /// применяет первую подходящую стратегию <see cref="IPointExtractor"/>.
    /// </summary>
    public sealed class PointExtractorRegistry
    {
        private readonly List<IPointExtractor> _extractors;

        public PointExtractorRegistry(IEnumerable<IPointExtractor> extractors)
        {
            if (extractors == null)
            {
                throw new ArgumentNullException(nameof(extractors));
            }

            _extractors = extractors.ToList();
        }

        /// <summary>Зарегистрированные стратегии.</summary>
        public IReadOnlyList<IPointExtractor> Extractors
        {
            get { return _extractors; }
        }

        /// <summary>
        /// Создаёт набор стратегий по умолчанию. Новые типы объектов добавляются здесь.
        /// </summary>
        public static PointExtractorRegistry CreateDefault()
        {
            return new PointExtractorRegistry(new IPointExtractor[]
            {
                new DbTextPointExtractor(),
                new MTextPointExtractor(),
            });
        }

        /// <summary>
        /// Фильтр выбора, пропускающий только объекты поддерживаемых типов (например, «TEXT,MTEXT»).
        /// </summary>
        public SelectionFilter CreateSelectionFilter()
        {
            string dxfNames = string.Join(",", _extractors.Select(e => e.DxfName).Distinct());
            return new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, dxfNames) });
        }

        /// <summary>
        /// Извлекает точки из выбранных объектов.
        /// </summary>
        /// <param name="transaction">Открытая транзакция для чтения объектов.</param>
        /// <param name="objectIds">Идентификаторы выбранных объектов.</param>
        public PointExtractionResult Extract(Transaction transaction, IEnumerable<ObjectId> objectIds)
        {
            if (transaction == null)
            {
                throw new ArgumentNullException(nameof(transaction));
            }

            if (objectIds == null)
            {
                throw new ArgumentNullException(nameof(objectIds));
            }

            var points = new List<SurveyPoint>();
            int invalid = 0;
            int unsupported = 0;

            foreach (ObjectId id in objectIds)
            {
                if (id.IsNull || id.IsErased || !id.IsValid)
                {
                    unsupported++;
                    continue;
                }

                var entity = transaction.GetObject(id, OpenMode.ForRead) as Entity;
                IPointExtractor extractor = entity == null ? null : _extractors.FirstOrDefault(e => e.CanExtract(entity));
                if (extractor == null)
                {
                    unsupported++;
                    continue;
                }

                SurveyPoint point;
                if (extractor.TryExtract(entity, out point))
                {
                    points.Add(point);
                }
                else
                {
                    invalid++;
                }
            }

            return new PointExtractionResult(points, invalid, unsupported);
        }
    }

    /// <summary>Результат извлечения точек из выбранных объектов.</summary>
    public sealed class PointExtractionResult
    {
        public PointExtractionResult(IReadOnlyList<SurveyPoint> points, int invalidCount, int unsupportedCount)
        {
            Points = points;
            InvalidCount = invalidCount;
            UnsupportedCount = unsupportedCount;
        }

        /// <summary>Распознанные точки.</summary>
        public IReadOnlyList<SurveyPoint> Points { get; }

        /// <summary>Количество пропущенных объектов, из текста которых не удалось извлечь число.</summary>
        public int InvalidCount { get; }

        /// <summary>Количество объектов неподдерживаемого типа.</summary>
        public int UnsupportedCount { get; }
    }
}
