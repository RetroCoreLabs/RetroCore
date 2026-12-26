using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.BreakpointsToolViewModel"/>.</summary>
    public partial class BreakpointsToolView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public BreakpointsToolView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
