using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Views
{
    /// <summary>
    /// View for <see cref="RetroCore.Desktop.ViewModels.ConsolePanelViewModel"/>; hosts the
    /// embedded console control. Resolved by the <see cref="RetroCore.Desktop.ViewLocator"/>.
    /// </summary>
    public partial class ConsolePanelView : UserControl
    {
        /// <summary>
        /// Initializes the view.
        /// </summary>
        public ConsolePanelView()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Loads the XAML for this view.
        /// </summary>
        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
