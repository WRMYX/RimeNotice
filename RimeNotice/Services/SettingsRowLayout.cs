using System;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace RimeNotice.Services;
public static class SettingsRowLayout
{
    private sealed class EditorState
    {
        public double OriginalWidth;
        public bool HasOriginalWidth;
        public bool Initialized;
        public bool LastNarrow;
        public double LastAvailable;
    }
    private static readonly ConditionalWeakTable<FrameworkElement, EditorState> States = new();

    public static void Apply(Grid row)
    {
        if (row.ActualWidth <= 0 || row.Children.Count < 2 || row.Children[1] is not FrameworkElement editor) return;
        var labels = (FrameworkElement)row.Children[0];
        double available = Math.Max(0, row.ActualWidth - row.Padding.Left - row.Padding.Right);
        var state = States.GetValue(editor, static e => new EditorState
        {
            HasOriginalWidth = double.IsFinite(e.Width),
            OriginalWidth = double.IsFinite(e.Width) ? e.Width : double.NaN
        });
        bool isToggle = editor is ToggleSwitch;
        double naturalWidth = isToggle ? 52 : state.HasOriginalWidth ? state.OriginalWidth : (editor.MinWidth > 0 ? editor.MinWidth : 180);
        bool narrow = isToggle ? available < 220 : available < naturalWidth + 180;
        if (state.Initialized && state.LastNarrow == narrow && Math.Abs(state.LastAvailable - available) < 0.5) return;
        state.Initialized = true;
        state.LastNarrow = narrow;
        state.LastAvailable = available;

        row.RowSpacing = narrow ? 8 : 0;
        labels.VerticalAlignment = VerticalAlignment.Center;
        if (editor is ToggleSwitch toggle) { toggle.MinWidth = 0; toggle.Width = 52; }
        else if (narrow) { editor.Width = double.NaN; }
        else { editor.Width = state.HasOriginalWidth ? state.OriginalWidth : double.NaN; }

        Grid.SetColumn(editor, narrow ? 0 : 1);
        Grid.SetRow(editor, narrow ? 1 : 0);
        Grid.SetColumnSpan(editor, narrow ? 2 : 1);
        Grid.SetColumnSpan(labels, narrow ? 2 : 1);
        editor.HorizontalAlignment = narrow ? (isToggle ? HorizontalAlignment.Left : HorizontalAlignment.Stretch) : HorizontalAlignment.Right;
        editor.VerticalAlignment = VerticalAlignment.Center;
        if (editor is Control control && !isToggle)
            control.VerticalContentAlignment = VerticalAlignment.Center;
        editor.MaxWidth = available;
        editor.Margin = new Thickness(0);
    }
}
