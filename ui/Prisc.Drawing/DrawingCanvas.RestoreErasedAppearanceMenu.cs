using System;
using System.ComponentModel;
using Avalonia.Controls;
using Prisc.Drawing.Graphics;
using Prisc.Localization;

namespace Prisc.Drawing;

public partial class DrawingCanvas
{
    /// <summary>One action in an existing object menu. In the layers menu the row must
    /// be the current sole selection; this allows selecting even a completely erased
    /// object's layer without changing the usual right-click canvas hit test.</summary>
    public MenuItem CreateRestoreErasedAppearanceMenuItem(ContextMenu owner, GraphicBase row = null)
    {
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        const string label = "Extra_RestoreErasedAppearance";
        const string description = "Extra_RestoreErasedAppearance_Tip";
        var item = new MenuItem
        {
            Name = "RestoreErasedAppearanceMenuItem",
            Header = EditorText.T(label),
            IsVisible = false,
            IsEnabled = false
        };
        ToolTip.SetTip(item, EditorText.T(description));

        GraphicBase target = null;
        bool listening = false, refreshing = false;
        void Refresh()
        {
            if (refreshing) return;
            refreshing = true;
            try
            {
                var selected = GraphicsList.SelectedItems;
                bool eligible = listening && target != null && selected.Length == 1 &&
                    ReferenceEquals(selected[0], target) && (row == null || ReferenceEquals(row, target)) &&
                    CheckRestoreErasedAppearance() == RestoreErasedAppearanceBlock.None;
                item.IsVisible = item.IsEnabled = eligible;
            }
            finally { refreshing = false; }
        }
        void SelectionChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(GraphicCollection.SelectedItems)) Refresh();
        }
        void TargetChanged(object sender, PropertyChangedEventArgs e) => Refresh();

        void Stop()
        {
            if (listening)
            {
                GraphicsList.PropertyChanged -= SelectionChanged;
                if (target != null) target.PropertyChanged -= TargetChanged;
            }
            listening = false;
            target = null;
            item.IsVisible = item.IsEnabled = false;
        }

        owner.Opened += (_, _) =>
        {
            Stop();
            item.Header = EditorText.T(label);
            ToolTip.SetTip(item, EditorText.T(description));
            var selected = GraphicsList.SelectedItems;
            target = selected.Length == 1 ? selected[0] : null;
            listening = true;
            GraphicsList.PropertyChanged += SelectionChanged;
            if (target != null) target.PropertyChanged += TargetChanged;
            Refresh();
        };
        owner.Closed += (_, _) => Stop();
        item.Click += (_, _) =>
        {
            Refresh();
            // The context belongs to the object it opened on; if a delayed selection or
            // lock change invalidates it, never restore a different layer by accident.
            if (item.IsEnabled) RestoreErasedAppearance();
            Refresh();
        };
        return item;
    }
}
