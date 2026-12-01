using System.Globalization;

namespace ANCADLandscape.Core
{
    /// <summary>
    /// Геодезическая точка (пикет) с координатами в плане (X, Y) и высотой Z.
    /// Не зависит от API AutoCAD, поэтому может использоваться и тестироваться отдельно.
    /// </summary>
    public struct SurveyPoint
    {
        /// <summary>Координата X (в единицах чертежа, МСК).</summary>
        public double X { get; }

        /// <summary>Координата Y (в единицах чертежа, МСК).</summary>
        public double Y { get; }

        /// <summary>Высотная отметка Z.</summary>
        public double Z { get; }

        public SurveyPoint(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "({0}; {1}; {2})", X, Y, Z);
        }
    }
}
