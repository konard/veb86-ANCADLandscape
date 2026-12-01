using System;
using System.Collections.Generic;
using System.Linq;
using ANCADLandscape.Core;
using Xunit;

namespace ANCADLandscape.Tests
{
    public class TinSurfaceBuilderTests
    {
        [Fact]
        public void Deduplicate_RemovesPointsEqualAfterRoundingToFourDecimals()
        {
            var points = new[]
            {
                new SurveyPoint(10.00001, 20.00004, 1.0),
                new SurveyPoint(10.00002, 20.00001, 2.0), // совпадает с первой после округления
                new SurveyPoint(10.0001, 20.0, 3.0),      // отличается на 0.0001 — уникальна
                new SurveyPoint(-0.00001, 0.00001, 4.0),
                new SurveyPoint(0.00001, -0.00001, 5.0),  // -0 и +0 после округления совпадают
            };

            int duplicates;
            List<SurveyPoint> unique = TinSurfaceBuilder.Deduplicate(points, out duplicates);

            Assert.Equal(2, duplicates);
            Assert.Equal(new[] { 1.0, 3.0, 4.0 }, unique.Select(p => p.Z));
        }

        [Fact]
        public void Deduplicate_SkipsNonFinitePoints()
        {
            var points = new[]
            {
                new SurveyPoint(double.NaN, 0, 1),
                new SurveyPoint(0, double.PositiveInfinity, 1),
                new SurveyPoint(0, 0, double.NaN),
                new SurveyPoint(1, 1, 1),
            };

            int duplicates;
            List<SurveyPoint> unique = TinSurfaceBuilder.Deduplicate(points, out duplicates);

            Assert.Single(unique);
            Assert.Equal(0, duplicates);
        }

        [Fact]
        public void Triangulate_SquareWithoutLimit_BuildsTwoCounterClockwiseTriangles()
        {
            var points = Square(10.0);

            TinMeshData mesh = TinSurfaceBuilder.Triangulate(points, 0.0);

            Assert.Equal(2, mesh.TriangleCount);
            Assert.Equal(2, mesh.SourceTriangleCount);
            Assert.Equal(0, mesh.FilteredLongEdgeTriangleCount);
            Assert.Equal(4, mesh.Vertices.Count);
            AssertAllCounterClockwise(mesh);
            // Высоты Z сохраняются.
            Assert.Equal(points.Select(p => p.Z).OrderBy(z => z), mesh.Vertices.Select(v => v.Z).OrderBy(z => z));
        }

        [Fact]
        public void Triangulate_ThrowsForLessThanThreePoints()
        {
            var points = new[] { new SurveyPoint(0, 0, 0), new SurveyPoint(1, 1, 1) };
            Assert.Throws<TinBuildException>(() => TinSurfaceBuilder.Triangulate(points, 0.0));
        }

        [Fact]
        public void Triangulate_ThrowsForCollinearPoints()
        {
            var points = Enumerable.Range(0, 10).Select(i => new SurveyPoint(i * 2.0, i * 3.0, i)).ToList();
            Assert.True(TinSurfaceBuilder.AreAllCollinear(points));
            Assert.Throws<TinBuildException>(() => TinSurfaceBuilder.Triangulate(points, 0.0));
        }

        [Fact]
        public void Triangulate_ThrowsForNegativeLimit()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => TinSurfaceBuilder.Triangulate(Square(1.0), -1.0));
        }

        [Fact]
        public void Triangulate_FiltersTrianglesWithEdgeLongerThanLimit()
        {
            // Две «коридорные» группы точек вдоль оси X, разнесённые на 100 единиц по Y:
            // без ограничения между ними образуются длинные перемычки.
            var points = new List<SurveyPoint>();
            for (int i = 0; i <= 10; i++)
            {
                points.Add(new SurveyPoint(i * 5.0, 0.0, 100.0 + i));
                points.Add(new SurveyPoint(i * 5.0 + 2.5, 4.0, 100.5 + i));
                points.Add(new SurveyPoint(i * 5.0, 100.0, 200.0 + i));
                points.Add(new SurveyPoint(i * 5.0 + 2.5, 104.0, 200.5 + i));
            }

            TinMeshData unlimited = TinSurfaceBuilder.Triangulate(points, 0.0);
            TinMeshData limited = TinSurfaceBuilder.Triangulate(points, 10.0);

            Assert.Equal(0, unlimited.FilteredLongEdgeTriangleCount);
            Assert.True(limited.FilteredLongEdgeTriangleCount > 0);
            Assert.Equal(unlimited.TriangleCount, limited.TriangleCount + limited.FilteredLongEdgeTriangleCount);

            // Ни одна сторона оставшихся треугольников не длиннее лимита.
            Assert.All(Triangles(limited), t =>
            {
                Assert.True(Distance(t.Item1, t.Item2) <= 10.0);
                Assert.True(Distance(t.Item2, t.Item3) <= 10.0);
                Assert.True(Distance(t.Item3, t.Item1) <= 10.0);
            });
            AssertAllCounterClockwise(limited);
        }

        [Fact]
        public void Triangulate_RemovesVerticesNotUsedByAnyTriangle()
        {
            // Квадрат 1×1 и удалённая точка: все треугольники с удалённой точкой отбрасываются,
            // и сама точка не должна остаться в сетке «висячей» вершиной.
            var points = Square(1.0).ToList();
            points.Add(new SurveyPoint(1000.0, 1000.0, 50.0));

            TinMeshData mesh = TinSurfaceBuilder.Triangulate(points, 5.0);

            Assert.Equal(2, mesh.TriangleCount);
            Assert.Equal(4, mesh.Vertices.Count);
            Assert.Equal(1, mesh.RemovedUnusedVertexCount);
            Assert.DoesNotContain(mesh.Vertices, v => v.X == 1000.0);
            Assert.All(mesh.TriangleIndices, i => Assert.InRange(i, 0, mesh.Vertices.Count - 1));
        }

        [Fact]
        public void Triangulate_AllTrianglesFilteredOut_ReturnsEmptyMesh()
        {
            TinMeshData mesh = TinSurfaceBuilder.Triangulate(Square(10.0), 1.0);

            Assert.Equal(0, mesh.TriangleCount);
            Assert.Equal(2, mesh.FilteredLongEdgeTriangleCount);
            Assert.Empty(mesh.Vertices);
        }

        [Fact]
        public void Triangulate_HandlesLargeGeodeticCoordinates()
        {
            // Координаты порядка МСК (миллионы метров) с шагом сетки 1 м.
            const double baseX = 7_452_000.0;
            const double baseY = 412_000.0;
            var points = new List<SurveyPoint>();
            for (int i = 0; i < 20; i++)
            {
                for (int j = 0; j < 20; j++)
                {
                    points.Add(new SurveyPoint(baseX + i + 0.01 * j, baseY + j, 150.0 + 0.1 * i));
                }
            }

            TinMeshData mesh = TinSurfaceBuilder.Triangulate(points, 2.0);

            Assert.Equal(400, mesh.Vertices.Count);
            Assert.Equal(2 * 19 * 19, mesh.TriangleCount);
            AssertAllCounterClockwise(mesh);
        }

        [Fact]
        public void Triangulate_EveryTriangleIndexIsValid_ForRandomPoints()
        {
            var random = new Random(12345);
            var points = Enumerable.Range(0, 500)
                .Select(_ => new SurveyPoint(random.NextDouble() * 1000.0, random.NextDouble() * 1000.0, random.NextDouble() * 10.0))
                .ToList();

            int duplicates;
            List<SurveyPoint> unique = TinSurfaceBuilder.Deduplicate(points, out duplicates);
            TinMeshData mesh = TinSurfaceBuilder.Triangulate(unique, 0.0);

            Assert.Equal(0, mesh.TriangleIndices.Count % 3);
            Assert.All(mesh.TriangleIndices, i => Assert.InRange(i, 0, mesh.Vertices.Count - 1));
            Assert.Equal(unique.Count, mesh.Vertices.Count);
            AssertAllCounterClockwise(mesh);
        }

        private static SurveyPoint[] Square(double size)
        {
            return new[]
            {
                new SurveyPoint(0.0, 0.0, 1.0),
                new SurveyPoint(size, 0.0, 2.0),
                new SurveyPoint(size, size, 3.0),
                new SurveyPoint(0.0, size, 4.0),
            };
        }

        private static IEnumerable<Tuple<SurveyPoint, SurveyPoint, SurveyPoint>> Triangles(TinMeshData mesh)
        {
            for (int i = 0; i < mesh.TriangleIndices.Count; i += 3)
            {
                yield return Tuple.Create(
                    mesh.Vertices[mesh.TriangleIndices[i]],
                    mesh.Vertices[mesh.TriangleIndices[i + 1]],
                    mesh.Vertices[mesh.TriangleIndices[i + 2]]);
            }
        }

        private static void AssertAllCounterClockwise(TinMeshData mesh)
        {
            Assert.All(Triangles(mesh), t =>
            {
                double cross = (t.Item2.X - t.Item1.X) * (t.Item3.Y - t.Item1.Y) - (t.Item2.Y - t.Item1.Y) * (t.Item3.X - t.Item1.X);
                Assert.True(cross > 0.0, "Треугольник должен быть ориентирован против часовой стрелки.");
            });
        }

        private static double Distance(SurveyPoint a, SurveyPoint b)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
