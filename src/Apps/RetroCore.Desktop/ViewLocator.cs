using System;

using Avalonia.Controls;
using Avalonia.Controls.Templates;

using CommunityToolkit.Mvvm.ComponentModel;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Resolves a view for a view model by naming convention: <c>FooViewModel</c> in the
    /// <c>...ViewModels</c> namespace maps to <c>FooView</c> in the <c>...Views</c> namespace.
    /// </summary>
    /// <remarks>
    /// Registered as an application-level <see cref="IDataTemplate"/> in <c>App.axaml</c>. Any
    /// place Avalonia needs to render an object as content — most importantly the Dock.Avalonia
    /// host materializing a dockable's content from its <c>Tool</c> / <c>Document</c> view model —
    /// runs the object through this locator.
    ///
    /// The convention this enforces (and that every later MVVM conversion must follow):
    ///  - View model: <c>RetroCore.Desktop.ViewModels.FooViewModel</c>.
    ///  - View:       <c>RetroCore.Desktop.Views.FooView</c>.
    ///
    /// Both RetroCore's own <see cref="RetroCore.Desktop.ViewModels.ViewModelBase"/> and
    /// Dock.Model.Mvvm's dockable base classes derive from CommunityToolkit's
    /// <see cref="ObservableObject"/>, so matching on that one base type covers both the shell view
    /// models and the docking panel view models without a second template.
    /// </remarks>
    public sealed class ViewLocator : IDataTemplate
    {
        /// <summary>
        /// Reports whether this template can build a view for the supplied object.
        /// </summary>
        /// <param name="data">
        /// The candidate data context (a view model).
        /// </param>
        /// <returns>
        /// <c>true</c> when <paramref name="data"/> is an observable view model this locator owns.
        /// </returns>
        public bool Match(object? data)
        {
            return data is ObservableObject;
        }

        /// <summary>
        /// Builds the view for a view model by mapping its type name to the matching view type.
        /// </summary>
        /// <param name="data">
        /// The view model to render.
        /// </param>
        /// <returns>
        /// The resolved view control, or a diagnostic <see cref="TextBlock"/> when no view type
        /// matches the convention (so a missing view is visible during development, not silent).
        /// </returns>
        public Control? Build(object? data)
        {
            if (data == null)
            {
                return null;
            }

            Type vmType = data.GetType();
            string vmName = vmType.FullName ?? vmType.Name;

            // FooViewModel (in ...ViewModels) -> FooView (in ...Views), same assembly.
            string viewName = vmName
                .Replace(".ViewModels.", ".Views.", StringComparison.Ordinal);
            if (viewName.EndsWith("ViewModel", StringComparison.Ordinal))
            {
                viewName = viewName.Substring(0, viewName.Length - "ViewModel".Length) + "View";
            }

            Type? viewType = vmType.Assembly.GetType(viewName);
            if (viewType == null)
            {
                return new TextBlock { Text = "View not found: " + viewName };
            }

            object? instance = Activator.CreateInstance(viewType);
            return instance as Control ?? new TextBlock { Text = "Not a Control: " + viewName };
        }
    }
}
