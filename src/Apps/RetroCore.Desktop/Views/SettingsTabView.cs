//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using Avalonia;
using Avalonia.Controls;
using RetroCore.Desktop.ViewModels;

namespace RetroCore.Desktop.Views
{
    /// <summary>
    /// View for <see cref="SettingsTabViewModel"/>; hosts its one settings page. Resolved by the
    /// <see cref="ViewLocator"/>.
    /// </summary>
    /// <remarks>
    /// The page is one control for the life of the tab, and a control can have only one parent, so
    /// the view holds it only while the view itself is on screen.
    /// </remarks>
    public sealed class SettingsTabView : UserControl
    {
        /// <summary>True while the view is in a window.</summary>
        private bool _shown;

        /// <inheritdoc/>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _shown = true;
            TakePage();
        }

        /// <inheritdoc/>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            _shown = false;
            Content = null;
            base.OnDetachedFromVisualTree(e);
        }

        /// <inheritdoc/>
        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            if (_shown) TakePage();
        }

        /// <summary>Shows the page of the tab this view is for.</summary>
        private void TakePage()
        {
            if (DataContext is not SettingsTabViewModel tab) return;
            if (tab.Settings.Parent is SettingsTabView other && !ReferenceEquals(other, this)) other.Content = null;
            Content = tab.Settings;
        }
    }
}
