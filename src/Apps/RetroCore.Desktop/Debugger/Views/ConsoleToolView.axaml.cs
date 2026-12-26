using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.ConsoleToolViewModel"/>.</summary>
    public partial class ConsoleToolView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public ConsoleToolView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
