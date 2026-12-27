using System;

namespace Prisc.Drawing
{
    /// <summary>
    /// Exception thrown by DrawingCanvas Load and Save methods
    /// </summary>
    public class DrawingCanvasException : Exception
    {
        public DrawingCanvasException(string message)
            : base(message)
        { }

        public DrawingCanvasException(string message, Exception innerException)
            : base(message, innerException)
        { }

        public DrawingCanvasException()
            : base(Prisc.Localization.EditorText.T("Extra_UnknownError"))
        { }
    }
}
