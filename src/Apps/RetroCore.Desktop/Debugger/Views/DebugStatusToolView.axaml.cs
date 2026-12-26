using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.DebugStatusToolViewModel"/>.</summary>
    public partial class DebugStatusToolView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public DebugStatusToolView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
