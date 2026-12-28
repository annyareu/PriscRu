using System;
using System.IO;

namespace Prisc.UI.VideoEditor
{
    /// <summary>Source selection for the direct file actions; deliberately independent of the
    /// output preset, project linkage and selected timeline clip.</summary>
    internal static class OriginalVideoActions
    {
        internal static string ResolvePath(string recordingPath, string initialFilePath) =>
            !String.IsNullOrWhiteSpace(recordingPath) ? recordingPath :
            !String.IsNullOrWhiteSpace(initialFilePath) ? initialFilePath : null;

        internal static bool CanOpen(string path) => !String.IsNullOrWhiteSpace(path) && File.Exists(path);
    }
}
