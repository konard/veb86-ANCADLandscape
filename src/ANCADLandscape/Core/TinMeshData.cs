using System.Collections.Generic;

namespace ANCADLandscape.Core
{
    /// <summary>
    /// Результат триангуляции: вершины и треугольные грани будущей поверхности,
    /// а также статистика фильтрации. Не зависит от API AutoCAD.
    /// </summary>
    public sealed class TinMeshData
    {
        public TinMeshData(
            IReadOnlyList<SurveyPoint> vertices,
            IReadOnlyList<int> triangleIndices,
            int sourceTriangleCount,
            int filteredLongEdgeTriangleCount,
            int degenerateTriangleCount,
            int removedUnusedVertexCount)
        {
            Vertices = vertices;
            TriangleIndices = triangleIndices;
            SourceTriangleCount = sourceTriangleCount;
            FilteredLongEdgeTriangleCount = filteredLongEdgeTriangleCount;
            DegenerateTriangleCount = degenerateTriangleCount;
            RemovedUnusedVertexCount = removedUnusedVertexCount;
        }

        /// <summary>
        /// Вершины сетки. Содержит только вершины, задействованные хотя бы в одном треугольнике
        /// («висячие» вершины, оставшиеся после отбрасывания длинных рёбер, удалены).
        /// </summary>
        public IReadOnlyList<SurveyPoint> Vertices { get; }

        /// <summary>
        /// Индексы вершин треугольников — плоский список троек (i0, i1, i2, i0, i1, i2, ...).
        /// Все треугольники ориентированы против часовой стрелки в плане (нормаль направлена вверх).
        /// </summary>
        public IReadOnlyList<int> TriangleIndices { get; }

        /// <summary>Количество построенных (оставшихся после фильтрации) треугольников.</summary>
        public int TriangleCount
        {
            get { return TriangleIndices.Count / 3; }
        }

        /// <summary>Количество треугольников, полученных из DelaunatorSharp до фильтрации.</summary>
        public int SourceTriangleCount { get; }

        /// <summary>Количество треугольников, отброшенных из-за превышения максимальной длины ребра.</summary>
        public int FilteredLongEdgeTriangleCount { get; }

        /// <summary>Количество отброшенных вырожденных (нулевой площади) треугольников.</summary>
        public int DegenerateTriangleCount { get; }

        /// <summary>Количество удалённых вершин, не вошедших ни в один треугольник.</summary>
        public int RemovedUnusedVertexCount { get; }
    }
}
