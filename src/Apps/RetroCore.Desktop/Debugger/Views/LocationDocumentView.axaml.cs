using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.LocationDocumentViewModel"/>.</summary>
    public partial class LocationDocumentView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public LocationDocumentView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
