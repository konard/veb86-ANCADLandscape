using System;

namespace ANCADLandscape.Core
{
    /// <summary>
    /// Ожидаемая (пользовательская) ошибка построения поверхности: недостаточно точек,
    /// все точки лежат на одной прямой и т.п. Сообщение выводится в командную строку как есть.
    /// </summary>
    [Serializable]
    public sealed class TinBuildException : Exception
    {
        public TinBuildException(string message)
            : base(message)
        {
        }

        public TinBuildException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
