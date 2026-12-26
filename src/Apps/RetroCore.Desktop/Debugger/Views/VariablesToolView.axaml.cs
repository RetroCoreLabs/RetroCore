using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>View for <see cref="RetroCore.Desktop.Debugger.ViewModels.VariablesToolViewModel"/>.</summary>
    public partial class VariablesToolView : UserControl
    {
        /// <summary>Initializes the view.</summary>
        public VariablesToolView()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
