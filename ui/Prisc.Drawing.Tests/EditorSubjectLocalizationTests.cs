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

        [AvaloniaTheory]
        [InlineData("ru-RU", "Закрашенный\nпрямоугольник", "Нумерация\nшагов", "Закрашенный прямоугольник", "Нумерация шагов", "Прямоугольник")]
        [InlineData("en-US", "Filled\nRectangle", "Step\nCount", "Filled Rectangle", "Step Count", "Rectangle")]
        public void OnlyPropertyBarUsesTwoExplicitLines_OrdinaryNamesAndObjectIdentityStayUnchanged(string culture, string filled, string count, string fullFilled, string fullCount, string ordinary)
        {
            var previous = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                var canvas = new DrawingCanvas { Tool = ToolType.FilledRectangle };
                Assert.Equal("Filled Rectangle", canvas.SubjectName);
                Assert.Equal(filled, canvas.SubjectDisplayName);
                Assert.True(canvas.IsMultilineSubjectDisplayName);
                Assert.Equal(fullFilled, EditorText.DisplayName("Filled Rectangle"));
                canvas.Tool = ToolType.Count;
                Assert.Equal("Step Count", canvas.SubjectName);
                Assert.Equal(count, canvas.SubjectDisplayName);
                Assert.True(canvas.IsMultilineSubjectDisplayName);
                Assert.Equal(fullCount, EditorText.DisplayName("Step Count"));
                canvas.Tool = ToolType.Rectangle;
                Assert.Equal(ordinary, canvas.SubjectDisplayName);
                Assert.False(canvas.IsMultilineSubjectDisplayName);
                // The user explicitly excluded G / Move-Delete Region from caption changes.
                canvas.Tool = ToolType.ImageRegion;
                Assert.Equal("Move / Delete Region", canvas.SubjectName);
                Assert.Equal(EditorText.DisplayName("Move / Delete Region"), canvas.SubjectDisplayName);
                Assert.DoesNotContain("\n", canvas.SubjectDisplayName);
                Assert.False(canvas.IsMultilineSubjectDisplayName);
                var shape = new GraphicFilledRectangle(Colors.Red, new Rect(0,0,20,30));
                canvas.GraphicsList.Add(shape);
                canvas.Tool = ToolType.Pointer;
                shape.IsSelected = true; // synchronous selection validation, as in the original fixture
                Assert.Single(canvas.GraphicsList.SelectedItems);
                Assert.Equal("Filled Rectangle",canvas.SubjectName);
                Assert.Equal(filled,canvas.SubjectDisplayName);
                Assert.True(canvas.IsMultilineSubjectDisplayName);
                Assert.Equal(typeof(GraphicFilledRectangle),shape.GetType());
            }
            finally { CultureInfo.CurrentUICulture = previous; }
        }

    }
}
