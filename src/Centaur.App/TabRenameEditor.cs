using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Centaur.App;

/// <summary>
/// The in-place rename box for one tab: swaps itself for the tab's label while editing, and
/// reports the new name on Enter or focus loss. Escape leaves the name alone.
/// </summary>
sealed class TabRenameEditor
{
    readonly TextBlock label;
    readonly string title;
    readonly Action<string> renamed;

    // Sized and placed like the label it replaces - same font, centred, no fill or frame -
    // so editing reads as the tab's own text gaining a caret, not a box dropped on top.
    readonly TextBox editor = new()
    {
        FontSize = 12,
        MinHeight = 0,
        MinWidth = 0,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        // The label's own margins, close-button gutter included, so the text does not shift.
        Margin = new Thickness(12, 0, 20, 0),
        Padding = new Thickness(0),
        BorderThickness = new Thickness(0),
        CornerRadius = new CornerRadius(0),
        IsVisible = false,
        IsHitTestVisible = true,
    };

    /// <summary>Raised as editing starts and ends, so the tab can get its close button out
    /// of the way and hand the whole chip over to the box.</summary>
    public event Action<bool>? EditingChanged;

    public TabRenameEditor(Panel panel, TextBlock label, string title, Action<string> renamed)
    {
        this.label = label;
        this.title = title;
        this.renamed = renamed;

        // Fluent paints the box through theme resources rather than properties, and with no
        // theme variant set those resolve light - a white box with a blue selection. Overriding
        // them with a transparent fill lets the tab's own background show through.
        OverlayTheme.StyleTextBox(
            editor,
            TabColors.editorBg,
            TabColors.activeText,
            TabColors.editorBorder,
            TabColors.activeText
        );
        editor.SelectionBrush = TabColors.editorSelection;
        editor.SelectionForegroundBrush = TabColors.activeText;
        editor.FocusAdorner = null;

        panel.Children.Add(editor);
        editor.KeyDown += (_, e) => OnKeyDown(e);
        editor.LostFocus += (_, _) => Commit();
    }

    public void Start()
    {
        editor.Text = title;
        label.IsVisible = false;
        editor.IsVisible = true;
        editor.Focus();
        editor.SelectAll();
        EditingChanged?.Invoke(true);
    }

    void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Commit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Cancel();
            e.Handled = true;
        }
    }

    void Commit()
    {
        if (!editor.IsVisible)
        {
            return;
        }

        var newName = editor.Text?.Trim();
        Cancel();
        if (!string.IsNullOrEmpty(newName))
        {
            renamed(newName);
        }
    }

    void Cancel()
    {
        editor.IsVisible = false;
        label.IsVisible = true;
        EditingChanged?.Invoke(false);
    }
}
