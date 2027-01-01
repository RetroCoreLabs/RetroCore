using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

namespace RetroCore.Desktop.Debugger.Views
{
    // Views resolved by the ViewLocator convention (FooViewModel -> FooView). MemoryDocumentView is the
    // inline Memory document tab.

    /// <summary>View for the inline Memory document tab: the memory panel itself.</summary>
    public sealed class MemoryDocumentView : UserControl
    {
        /// <summary>Builds the panel.</summary>
        public MemoryDocumentView()
        {
            MemoryFullToolView panel = new MemoryFullToolView();
            panel.Bind(StyledElement.DataContextProperty, new Binding("DataContext.Panel") { Source = this });
            Content = panel;
        }
    }
}
