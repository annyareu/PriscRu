using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Prisc.Drawing.Graphics;
using Prisc.Localization;
using Xunit;

namespace Prisc.Drawing.Tests
{
    public class EditorSubjectLocalizationTests
    {
        [AvaloniaFact]
        public void RussianDrawingPropertyBarAndContextMenu_KeepNeutralIdentity()
        {
            var previous = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
                var canvas = new DrawingCanvas { Tool = ToolType.None };
                Assert.Equal("Panning", canvas.SubjectName);
                Assert.Equal("Перемещение холста", canvas.SubjectDisplayName);
                canvas.Tool = ToolType.Pointer;
                Assert.Equal("Pointer", canvas.SubjectName);
                Assert.Equal("Выделение", canvas.SubjectDisplayName);
                var first = new GraphicRectangle(Colors.Red, 2, new Rect(10, 10, 100, 100));
                var second = new GraphicRectangle(Colors.Black, 2, new Rect(40, 40, 100, 100));
                canvas.GraphicsList.Add(first);
                canvas.GraphicsList.Add(second);
                first.IsSelected = true;
                Assert.Single(canvas.GraphicsList.SelectedItems); // synchronous selection validation
                Assert.Equal("Rectangle", canvas.SubjectName);
                Assert.Equal("Прямоугольник", canvas.SubjectDisplayName);
                second.IsSelected = true;
                Assert.Equal(2, canvas.GraphicsList.SelectedItems.Length);
                Assert.Equal("Multiple", canvas.SubjectName);
                Assert.Equal("Несколько объектов", canvas.SubjectDisplayName);
                Assert.NotEqual("_Undo", canvas.CommandUndo.Text);
                Assert.NotEqual("_Redo", canvas.CommandRedo.Text);
                Assert.Contains(canvas.ContextMenu.Items.OfType<MenuItem>(),
                    m => m.Header?.ToString() == Loc.T("Ui_Delete_baeca396").Replace("_", ""));
            }
            finally { CultureInfo.CurrentUICulture = previous; }
        }
    }
}
