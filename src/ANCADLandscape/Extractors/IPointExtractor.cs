using ANCADLandscape.Core;
using Autodesk.AutoCAD.DatabaseServices;

namespace ANCADLandscape.Extractors
{
    /// <summary>
    /// Стратегия извлечения геодезической точки (X, Y, Z) из объекта чертежа.
    /// Для поддержки нового типа объектов (блоки с атрибутами, DBPoint, полилинии и т.д.)
    /// достаточно реализовать этот интерфейс и зарегистрировать реализацию в <see cref="PointExtractorRegistry"/>.
    /// </summary>
    public interface IPointExtractor
    {
        /// <summary>
        /// DXF-имя обрабатываемого типа объектов (например, «TEXT», «MTEXT»).
        /// Используется для построения фильтра выбора объектов.
        /// </summary>
        string DxfName { get; }

        /// <summary>Возвращает <c>true</c>, если стратегия умеет обрабатывать данный объект.</summary>
        bool CanExtract(Entity entity);

        /// <summary>
        /// Пытается извлечь точку из объекта.
        /// </summary>
        /// <param name="entity">Объект чертежа, открытый на чтение.</param>
        /// <param name="point">Извлечённая точка.</param>
        /// <returns><c>false</c>, если данные объекта некорректны (например, в тексте нет числа).</returns>
        bool TryExtract(Entity entity, out SurveyPoint point);
    }
}
