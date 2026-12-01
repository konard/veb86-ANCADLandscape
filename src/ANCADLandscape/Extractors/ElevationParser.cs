using System.Globalization;
using System.Text.RegularExpressions;

namespace ANCADLandscape.Extractors
{
    /// <summary>
    /// Вспомогательный класс для извлечения высотной отметки из текстовой строки.
    /// Поддерживает записи вида «154.20», «+154.20», «154,20 м», «H=154.2», «-3,5».
    /// Не зависит от API AutoCAD.
    /// </summary>
    public static class ElevationParser
    {
        /// <summary>
        /// Регулярное выражение для поиска числа: необязательный знак, целая часть
        /// и необязательная дробная часть с точкой или запятой в качестве разделителя.
        /// Помимо «-» поддерживается типографский минус «−» (U+2212).
        /// </summary>
        private static readonly Regex NumberRegex = new Regex(
            @"[-+−]?\d+(?:[.,]\d+)?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// Пытается извлечь высоту из строки. Берётся первое найденное в строке число.
        /// </summary>
        /// <param name="text">Исходный текст (содержимое DBText или очищенный текст MText).</param>
        /// <param name="elevation">Извлечённое значение высоты.</param>
        /// <returns><c>true</c>, если удалось получить корректное конечное число типа double.</returns>
        public static bool TryParse(string text, out double elevation)
        {
            elevation = 0.0;

            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            Match match = NumberRegex.Match(text);
            if (!match.Success)
            {
                return false;
            }

            // Приводим к инвариантному формату: запятая -> точка, типографский минус -> «-».
            string normalized = match.Value
                .Replace(',', '.')
                .Replace('−', '-');

            double value;
            if (!double.TryParse(
                    normalized,
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out value))
            {
                return false;
            }

            // Отсекаем бесконечности и NaN на случай аномально длинных записей.
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return false;
            }

            elevation = value;
            return true;
        }
    }
}
