using CommunityToolkit.Mvvm.ComponentModel;

namespace RetroCore.Desktop.ViewModels
{
    /// <summary>
    /// Base class for every RetroCore view model.
    /// </summary>
    /// <remarks>
    /// RetroCore is converting the Avalonia front end to MVVM at the panel / command / gating
    /// layer (the performance-sensitive rendering controls keep their imperative code-behind —
    /// see <see cref="DisplayPanelViewModel"/>). All view models derive from this type so the
    /// conventions are uniform as the rest of the app is converted over time:
    ///  - View models live in the <c>RetroCore.Desktop.ViewModels</c> namespace
    ///    (folder <c>ViewModels/</c>) and are named <c>FooViewModel</c>.
    ///  - Their matching views live in the <c>RetroCore.Desktop.Views</c> namespace
    ///    (folder <c>Views/</c>) and are named <c>FooView</c>.
    ///  - The <see cref="ViewLocator"/> data template maps <c>FooViewModel</c> to <c>FooView</c>
    ///    by that naming convention, so a view is never wired up by hand.
    ///
    /// Deriving from CommunityToolkit.Mvvm's <see cref="ObservableObject"/> gives every view model
    /// <c>INotifyPropertyChanged</c>, the <c>[ObservableProperty]</c> source generator, and
    /// <c>[RelayCommand]</c> for command + CanExecute wiring.
    /// </remarks>
    public abstract class ViewModelBase : ObservableObject
    {
    }
}
