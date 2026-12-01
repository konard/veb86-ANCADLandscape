using System;
using System.Collections.Generic;
using ANCADLandscape.Core;
using DelaunatorSharp;

namespace ANCADLandscape
{
    /// <summary>
    /// Построитель TIN-поверхности.
    /// Эта часть класса содержит вычислительную логику, не зависящую от API AutoCAD:
    /// дедупликацию точек, вызов DelaunatorSharp и фильтрацию треугольников по длине ребра.
    /// Создание объекта SubDMesh находится в файле TinSurfaceBuilder.SubDMesh.cs.
    /// </summary>
    public static partial class TinSurfaceBuilder
    {
        /// <summary>Количество знаков после запятой при сравнении координат X, Y для дедупликации.</summary>
        public const int CoordinateDecimals = 4;

        /// <summary>Минимальное количество уникальных точек для построения поверхности.</summary>
        public const int MinimumPointCount = 3;

        /// <summary>
        /// Относительный допуск вырожденности треугольника: удвоенная площадь треугольника,
        /// делённая на квадрат его наибольшей стороны. Меньшие значения считаются нулевой площадью.
        /// </summary>
        private const double DegeneracyTolerance = 1e-10;

        /// <summary>
        /// Удаляет точки, совпадающие в плане (X, Y) с округлением до <see cref="CoordinateDecimals"/> знаков.
        /// Из группы совпадающих точек сохраняется первая встреченная (с её высотой Z).
        /// Точки с нечисловыми (NaN/бесконечными) координатами отбрасываются.
        /// </summary>
        /// <param name="points">Исходные точки.</param>
        /// <param name="duplicateCount">Количество отброшенных дубликатов.</param>
        /// <returns>Список уникальных точек в исходном порядке.</returns>
        public static List<SurveyPoint> Deduplicate(IEnumerable<SurveyPoint> points, out int duplicateCount)
        {
            if (points == null)
            {
                throw new ArgumentNullException(nameof(points));
            }

            var unique = new List<SurveyPoint>();
            var seen = new HashSet<PlanKey>();
            duplicateCount = 0;

            foreach (SurveyPoint point in points)
            {
                if (!IsFinite(point.X) || !IsFinite(point.Y) || !IsFinite(point.Z))
                {
                    continue;
                }

                var key = new PlanKey(RoundCoordinate(point.X), RoundCoordinate(point.Y));
                if (seen.Add(key))
                {
                    unique.Add(point);
                }
                else
                {
                    duplicateCount++;
                }
            }

            return unique;
        }

        /// <summary>
        /// Проверяет, лежат ли все точки на одной прямой в плане (в этом случае триангуляция невозможна).
        /// </summary>
        public static bool AreAllCollinear(IReadOnlyList<SurveyPoint> points)
        {
            if (points == null)
            {
                throw new ArgumentNullException(nameof(points));
            }

            if (points.Count < MinimumPointCount)
            {
                return true;
            }

            // Базовая точка и наиболее удалённая от неё точка задают направление прямой.
            SurveyPoint a = points[0];
            SurveyPoint b = a;
            double maxDistanceSquared = 0.0;
            foreach (SurveyPoint p in points)
            {
                double d = DistanceSquared(a, p);
                if (d > maxDistanceSquared)
                {
                    maxDistanceSquared = d;
                    b = p;
                }
            }

            if (maxDistanceSquared <= 0.0)
            {
                return true;
            }

            // Точка не лежит на прямой, если удвоенная площадь треугольника (a, b, p)
            // заметно отличается от нуля относительно масштаба набора точек.
            foreach (SurveyPoint p in points)
            {
                double cross = Cross(a, b, p);
                if (Math.Abs(cross) > DegeneracyTolerance * maxDistanceSquared)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Выполняет 2.5D-триангуляцию Делоне (по X, Y с сохранением Z) через DelaunatorSharp
        /// и отбрасывает треугольники, у которых хотя бы одна сторона в плане длиннее <paramref name="maxEdgeLength"/>.
        /// </summary>
        /// <param name="uniquePoints">Уникальные в плане точки (результат <see cref="Deduplicate"/>).</param>
        /// <param name="maxEdgeLength">Максимальная допустимая длина ребра в плане; 0 — без ограничения.</param>
        /// <returns>Данные сетки: вершины, грани и статистика фильтрации.</returns>
        /// <exception cref="TinBuildException">Точек меньше трёх или все точки лежат на одной прямой.</exception>
        public static TinMeshData Triangulate(IReadOnlyList<SurveyPoint> uniquePoints, double maxEdgeLength)
        {
            if (uniquePoints == null)
            {
                throw new ArgumentNullException(nameof(uniquePoints));
            }

            if (double.IsNaN(maxEdgeLength) || maxEdgeLength < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxEdgeLength), "Максимальная длина ребра не может быть отрицательной.");
            }

            if (uniquePoints.Count < MinimumPointCount)
            {
                throw new TinBuildException(string.Format(
                    "Недостаточно уникальных точек для построения поверхности: {0} (требуется не менее {1}).",
                    uniquePoints.Count,
                    MinimumPointCount));
            }

            if (AreAllCollinear(uniquePoints))
            {
                throw new TinBuildException("Все точки лежат на одной прямой в плане — построить поверхность невозможно.");
            }

            // Переносим начало координат в угол габарита набора точек: геодезические координаты
            // бывают большими (миллионы метров), а локальные значения повышают точность вычислений.
            double originX = double.PositiveInfinity;
            double originY = double.PositiveInfinity;
            foreach (SurveyPoint p in uniquePoints)
            {
                originX = Math.Min(originX, p.X);
                originY = Math.Min(originY, p.Y);
            }

            var input = new IPoint[uniquePoints.Count];
            for (int i = 0; i < uniquePoints.Count; i++)
            {
                input[i] = new Point(uniquePoints[i].X - originX, uniquePoints[i].Y - originY);
            }

            Delaunator delaunator;
            try
            {
                delaunator = new Delaunator(input);
            }
            catch (Exception ex)
            {
                throw new TinBuildException("Не удалось выполнить триангуляцию Делоне: " + ex.Message, ex);
            }

            int[] triangles = delaunator.Triangles;
            int sourceTriangleCount = triangles.Length / 3;
            bool limitEdges = maxEdgeLength > 0.0;
            double maxEdgeSquared = maxEdgeLength * maxEdgeLength;

            int filteredLongEdge = 0;
            int degenerate = 0;

            // Новый индекс для каждой исходной точки (-1 — точка не используется ни в одном треугольнике).
            var remap = new int[uniquePoints.Count];
            for (int i = 0; i < remap.Length; i++)
            {
                remap[i] = -1;
            }

            var vertices = new List<SurveyPoint>();
            var indices = new List<int>(triangles.Length);

            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int i0 = triangles[t];
                int i1 = triangles[t + 1];
                int i2 = triangles[t + 2];

                SurveyPoint p0 = uniquePoints[i0];
                SurveyPoint p1 = uniquePoints[i1];
                SurveyPoint p2 = uniquePoints[i2];

                double e01 = DistanceSquared(p0, p1);
                double e12 = DistanceSquared(p1, p2);
                double e20 = DistanceSquared(p2, p0);
                double longestSquared = Math.Max(e01, Math.Max(e12, e20));

                // Фильтрация длинных «перемычек»: достаточно одной стороны длиннее лимита.
                if (limitEdges && longestSquared > maxEdgeSquared)
                {
                    filteredLongEdge++;
                    continue;
                }

                double cross = Cross(p0, p1, p2);
                if (Math.Abs(cross) <= DegeneracyTolerance * longestSquared)
                {
                    degenerate++;
                    continue;
                }

                // Ориентируем грань против часовой стрелки в плане, чтобы нормаль смотрела вверх.
                if (cross < 0.0)
                {
                    int tmp = i1;
                    i1 = i2;
                    i2 = tmp;
                }

                indices.Add(MapVertex(i0, uniquePoints, remap, vertices));
                indices.Add(MapVertex(i1, uniquePoints, remap, vertices));
                indices.Add(MapVertex(i2, uniquePoints, remap, vertices));
            }

            int removedUnusedVertices = uniquePoints.Count - vertices.Count;

            return new TinMeshData(
                vertices,
                indices,
                sourceTriangleCount,
                filteredLongEdge,
                degenerate,
                removedUnusedVertices);
        }

        /// <summary>
        /// Возвращает индекс вершины в итоговой сетке, добавляя её при первом обращении.
        /// Так в сетку попадают только задействованные вершины (без «висячих»).
        /// </summary>
        private static int MapVertex(int sourceIndex, IReadOnlyList<SurveyPoint> source, int[] remap, List<SurveyPoint> vertices)
        {
            int mapped = remap[sourceIndex];
            if (mapped < 0)
            {
                mapped = vertices.Count;
                vertices.Add(source[sourceIndex]);
                remap[sourceIndex] = mapped;
            }

            return mapped;
        }

        /// <summary>Округление координаты для ключа дедупликации (с нормализацией -0 в +0).</summary>
        private static double RoundCoordinate(double value)
        {
            return Math.Round(value, CoordinateDecimals, MidpointRounding.AwayFromZero) + 0.0;
        }

        /// <summary>Квадрат расстояния между точками в плане XY.</summary>
        private static double DistanceSquared(SurveyPoint a, SurveyPoint b)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            return dx * dx + dy * dy;
        }

        /// <summary>
        /// Векторное произведение (b - a) × (c - a) в плане XY — удвоенная ориентированная площадь треугольника.
        /// Положительное значение — обход против часовой стрелки.
        /// </summary>
        private static double Cross(SurveyPoint a, SurveyPoint b, SurveyPoint c)
        {
            return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        /// <summary>Ключ дедупликации: округлённые координаты точки в плане.</summary>
        private struct PlanKey : IEquatable<PlanKey>
        {
            private readonly double _x;
            private readonly double _y;

            public PlanKey(double x, double y)
            {
                _x = x;
                _y = y;
            }

            public bool Equals(PlanKey other)
            {
                return _x.Equals(other._x) && _y.Equals(other._y);
            }

            public override bool Equals(object obj)
            {
                return obj is PlanKey && Equals((PlanKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (_x.GetHashCode() * 397) ^ _y.GetHashCode();
                }
            }
        }
    }
}
