using ANCADLandscape.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace ANCADLandscape.Extractors
{
    /// <summary>
    /// Извлечение точки из однострочного текста (DBText, DXF «TEXT»).
    /// X, Y — точка вставки текста; Z — число, найденное в содержимом текста.
    /// </summary>
    public sealed class DbTextPointExtractor : IPointExtractor
    {
        public string DxfName
        {
            get { return "TEXT"; }
        }

        public bool CanExtract(Entity entity)
        {
            // Проверяем точный тип: AttributeDefinition и AttributeReference тоже наследуются от DBText,
            // но они не являются самостоятельными высотными отметками.
            return entity != null && entity.GetType() == typeof(DBText);
        }

        public bool TryExtract(Entity entity, out SurveyPoint point)
        {
            point = default(SurveyPoint);

            var text = entity as DBText;
            if (text == null)
            {
                return false;
            }

            double elevation;
            if (!ElevationParser.TryParse(text.TextString, out elevation))
            {
                return false;
            }

            Point3d insertion = GetInsertionPoint(text);
            point = new SurveyPoint(insertion.X, insertion.Y, elevation);
            return true;
        }

        /// <summary>
        /// Определяет точку вставки текста с учётом выравнивания.
        /// Для стандартного выравнивания «Влево/По базовой линии» (Left/Base) AutoCAD хранит точку вставки
        /// в свойстве Position, для остальных выравниваний — в AlignmentPoint
        /// (Position при этом пересчитывается AutoCAD и не совпадает с указанной пользователем точкой).
        /// Исключение — режимы «Вписанный» (Align) и «По ширине» (Fit): у них точкой вставки является
        /// начало базовой линии (Position), а AlignmentPoint задаёт её конец.
        /// </summary>
        private static Point3d GetInsertionPoint(DBText text)
        {
            TextHorizontalMode horizontal = text.HorizontalMode;
            TextVerticalMode vertical = text.VerticalMode;

            bool isDefaultLeftBase = horizontal == TextHorizontalMode.TextLeft && vertical == TextVerticalMode.TextBase;
            bool isBaselineFitted = horizontal == TextHorizontalMode.TextAlign || horizontal == TextHorizontalMode.TextFit;

            if (isDefaultLeftBase || isBaselineFitted)
            {
                return text.Position;
            }

            return text.AlignmentPoint;
        }
    }
}
