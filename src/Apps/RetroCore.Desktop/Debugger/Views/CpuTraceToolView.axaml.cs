using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.CpuTraceToolViewModel"/>.</summary>
    public partial class CpuTraceToolView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public CpuTraceToolView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
