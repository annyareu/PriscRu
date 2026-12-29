using System;
using Avalonia;
using Avalonia.Input;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing.Tools
{
    internal class ToolDraggable<T> : ToolDrawOrSelect where T : GraphicBase
    {
        private readonly Func<Point, T> _create;
        private readonly Action<Point, T> _update;
        private readonly Action<T> _end;

        private T _instance;

        public ToolDraggable(Func<Cursor> cursor, Func<Point, T> create, Action<Point, T> update, Action<T> end = null, SnapMode snapMode = SnapMode.None)
            : base(cursor, snapMode)
        {
            _create = create;
            _update = update;
            _end = end;
        }

        // A geometric tool can manipulate all six geometric annotation kinds. Use exact
        // classes: text, bitmap, sticky notes and selection rectangles inherit GraphicRectangle
        // too, but are placement surfaces or different tools, not geometry targets.
        protected override bool AcceptsGraphic(GraphicBase graphic)
        {
            var type = graphic.GetType();
            return type == typeof(GraphicRectangle) || type == typeof(GraphicEllipse)
                || (type == typeof(GraphicFilledRectangle) && graphic is GraphicFilledRectangle { IsRegionCover: false })
                || type == typeof(GraphicLine) || type == typeof(GraphicArrow) || type == typeof(GraphicMeasure);
        }

        protected override void OnMouseDownImpl(DrawingCanvas canvas, Point pt)
        {
            _instance = _create(pt);
            _instance.IsSelected = true;
            canvas.GraphicsList.Add(_instance);
        }

        protected override void OnMouseMoveImpl(DrawingCanvas canvas, Point pt)
        {
            if (_instance != null)
            {
                _update?.Invoke(pt, _instance);
            }
        }

        protected override void OnMouseUpImpl(DrawingCanvas canvas)
        {
            if (_instance != null)
            {
                _end?.Invoke(_instance);
                _instance.Normalize();
                canvas.AddCommandToHistory(false);
                _instance = null;
            }
        }

        public override void AbortOperation(DrawingCanvas canvas)
        {
            base.AbortOperation(canvas);
            if (_instance != null)
            {
                canvas.GraphicsList.Remove(_instance);
                _instance = null;
            }
        }
    }
}
