using System;
using ANCADLandscape.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace ANCADLandscape
{
    /// <summary>
    /// Построитель TIN-поверхности.
    /// Эта часть класса отвечает за генерацию нативного объекта AutoCAD SubDMesh.
    /// </summary>
    public static partial class TinSurfaceBuilder
    {
        /// <summary>Уровень сглаживания SubDMesh: 0 — строгие плоские треугольные грани.</summary>
        public const int SmoothLevel = 0;

        /// <summary>
        /// Создаёт объект SubDMesh по данным триангуляции и добавляет его в текущее пространство чертежа.
        /// </summary>
        /// <param name="transaction">Открытая транзакция (фиксация выполняется вызывающим кодом).</param>
        /// <param name="database">База данных чертежа.</param>
        /// <param name="meshData">Вершины и грани сетки (результат <see cref="Triangulate"/>).</param>
        /// <returns>Идентификатор созданного объекта.</returns>
        public static ObjectId CreateSubDMesh(Transaction transaction, Database database, TinMeshData meshData)
        {
            if (transaction == null)
            {
                throw new ArgumentNullException(nameof(transaction));
            }

            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            if (meshData == null)
            {
                throw new ArgumentNullException(nameof(meshData));
            }

            if (meshData.TriangleCount == 0)
            {
                throw new TinBuildException("Нет треугольников для построения поверхности.");
            }

            // Коллекция вершин сетки.
            var vertices = new Point3dCollection();
            foreach (SurveyPoint point in meshData.Vertices)
            {
                vertices.Add(new Point3d(point.X, point.Y, point.Z));
            }

            // Коллекция граней в формате SubDMesh: [3, i0, i1, i2, 3, i0, i1, i2, ...].
            var faces = new Int32Collection(meshData.TriangleCount * 4);
            for (int i = 0; i < meshData.TriangleIndices.Count; i += 3)
            {
                faces.Add(3);
                faces.Add(meshData.TriangleIndices[i]);
                faces.Add(meshData.TriangleIndices[i + 1]);
                faces.Add(meshData.TriangleIndices[i + 2]);
            }

            var space = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForWrite);

            using (var mesh = new SubDMesh())
            {
                mesh.SetDatabaseDefaults(database);
                mesh.SetSubDMesh(vertices, faces, SmoothLevel);

                ObjectId id = space.AppendEntity(mesh);
                transaction.AddNewlyCreatedDBObject(mesh, true);
                return id;
            }
        }
    }
}
