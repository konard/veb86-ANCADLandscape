using ANCADLandscape.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace ANCADLandscape.Extractors
{
    /// <summary>
    /// Извлечение точки из многострочного текста (MText, DXF «MTEXT»).
    /// X, Y — точка вставки (Location); Z — число из текста, очищенного от форматирования.
    /// </summary>
    public sealed class MTextPointExtractor : IPointExtractor
    {
        public string DxfName
        {
            get { return "MTEXT"; }
        }

        public bool CanExtract(Entity entity)
        {
            return entity is MText;
        }

        public bool TryExtract(Entity entity, out SurveyPoint point)
        {
            point = default(SurveyPoint);

            var mtext = entity as MText;
            if (mtext == null)
            {
                return false;
            }

            // Свойство Text возвращает строку без кодов форматирования (шрифт, цвет, высота и т.п.),
            // в отличие от Contents, содержащего «сырые» управляющие последовательности.
            double elevation;
            if (!ElevationParser.TryParse(mtext.Text, out elevation))
            {
                return false;
            }

            Point3d location = mtext.Location;
            point = new SurveyPoint(location.X, location.Y, elevation);
            return true;
        }
    }
}
