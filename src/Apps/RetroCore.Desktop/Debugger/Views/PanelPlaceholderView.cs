using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>
    /// Shared placeholder view for panels whose full UI lands in a later phase (P4+). Renders the
    /// dockable's <c>Title</c> so the tab strip + layout are complete and visually correct now.
    /// </summary>
    public class PanelPlaceholderView : UserControl
    {
        /// <summary>Builds the placeholder content (title text bound to the panel's <c>Title</c>).</summary>
        public PanelPlaceholderView()
        {
            TextBlock text = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)),
                FontSize = 13,
            };
            // Bind to the dockable VM's Title (Tool/Document.Title).
            text.Bind(TextBlock.TextProperty, new Binding("Title") { StringFormat = "{0} — coming soon (P4)" });
            Content = text;
        }
    }
}
