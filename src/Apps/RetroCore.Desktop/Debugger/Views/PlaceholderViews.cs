using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace RetroCore.Desktop.Debugger.Views
{
    // Views resolved by the ViewLocator convention (FooViewModel -> FooView). MemoryDocumentView is the
    // inline Memory document tab (redundant with the Memory tool, so it stays a "coming soon"
    // placeholder). Symbols / Modules / Terminal show an honest "not available" note for RetroCore
    // machines (no symbol map / single image / serial console not yet wired).

    /// <summary>Placeholder view for the inline Memory document tab.</summary>
    public sealed class MemoryDocumentView : PanelPlaceholderView { }

    /// <summary>
    /// Base for panels that show a fixed "not available" note (no live data for RetroCore machines yet).
    /// </summary>
    public abstract class PanelNoteView : UserControl
    {
        /// <summary>Builds the centered note text.</summary>
        protected PanelNoteView()
        {
            Content = new TextBlock
            {
                Text = NoteText,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                MaxWidth = 360,
            };
        }

        /// <summary>The note text to display.</summary>
        protected abstract string NoteText { get; }
    }

    /// <summary>Symbols document — no symbol map for most RetroCore machines.</summary>
    public sealed class SymbolsDocumentView : PanelNoteView
    {
        /// <inheritdoc/>
        protected override string NoteText => "No symbol information available for this machine.";
    }

    /// <summary>Modules document — RetroCore machines are single-image.</summary>
    public sealed class ModulesDocumentView : PanelNoteView
    {
        /// <inheritdoc/>
        protected override string NoteText => "No modules — single-image machine.";
    }

    /// <summary>Terminal I/O — serial-console capture not yet wired.</summary>
    public sealed class TerminalToolView : PanelNoteView
    {
        /// <inheritdoc/>
        protected override string NoteText => "Terminal I/O — machine serial console capture is not yet wired.";
    }
}
