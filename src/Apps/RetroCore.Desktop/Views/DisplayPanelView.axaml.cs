using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RetroCore.Desktop.Views
{
    /// <summary>
    /// View for <see cref="RetroCore.Desktop.ViewModels.DisplayPanelViewModel"/>; hosts the
    /// machine display control. Resolved by the <see cref="RetroCore.Desktop.ViewLocator"/>.
    /// </summary>
    public partial class DisplayPanelView : UserControl
    {
        /// <summary>
        /// Initializes the view.
        /// </summary>
        public DisplayPanelView()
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
