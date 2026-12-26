using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.DapLogToolViewModel"/>.</summary>
    public partial class DapLogToolView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public DapLogToolView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
