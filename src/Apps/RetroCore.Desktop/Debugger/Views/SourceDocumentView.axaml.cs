using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.SourceDocumentViewModel"/>.</summary>
    public partial class SourceDocumentView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public SourceDocumentView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
