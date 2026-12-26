using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.StackToolViewModel"/>.</summary>
    public partial class StackToolView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public StackToolView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
