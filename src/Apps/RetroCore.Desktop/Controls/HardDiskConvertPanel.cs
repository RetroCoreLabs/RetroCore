//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The hard disks of the setup on the settings window's Media page, each with a Convert...
    /// button that converts it between raw (.img, .hdd) and fixed VHD (.vhd) into a new file
    /// (<see cref="ConvertDiskWindow"/>).
    /// </summary>
    /// <remarks>
    /// The buttons are shown only while the machine is powered off: a running machine may be
    /// writing to the disk, and a copy taken then could catch it half way. While the machine runs a
    /// line says to power it off. Control names, for tests: <c>convert-disk-N</c> for the button of
    /// the Nth disk, <c>convert-disk-off-note</c> for the line.
    /// </remarks>
    public sealed class HardDiskConvertPanel : StackPanel
    {
        /// <summary>
        /// Builds the panel.
        /// </summary>
        /// <param name="labels">
        /// What to call each disk, such as "hdd 0: dos.img".
        /// </param>
        /// <param name="paths">
        /// The image file of each disk, in the same order.
        /// </param>
        /// <param name="machineOff">
        /// True while the machine is powered off.
        /// </param>
        public HardDiskConvertPanel(IReadOnlyList<string> labels, IReadOnlyList<string> paths, bool machineOff)
        {
            if (labels == null) throw new ArgumentNullException(nameof(labels));
            if (paths == null) throw new ArgumentNullException(nameof(paths));
            Spacing = 4;
            Margin = new Thickness(0, 8, 0, 8);
            Children.Add(new TextBlock { Text = "Hard disks: convert between raw (.img, .hdd) and fixed VHD (.vhd), into a new file", Foreground = Themes.ThemeBrushes.PrimaryText, FontWeight = Avalonia.Media.FontWeight.SemiBold });
            if (!machineOff)
            {
                Children.Add(new TextBlock { Name = "convert-disk-off-note", Text = "Power Off the machine to convert its hard disks.", Foreground = Themes.ThemeBrushes.SecondaryText });
            }
            for (int i = 0; i < labels.Count && i < paths.Count; i++)
            {
                StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new TextBlock { Text = labels[i], Foreground = Themes.ThemeBrushes.PrimaryText, VerticalAlignment = VerticalAlignment.Center });
                if (machineOff)
                {
                    Button convert = new Button { Name = "convert-disk-" + i, Content = "Convert...", Tag = paths[i] };
                    convert.Click += OnConvertClick;
                    row.Children.Add(convert);
                }
                Children.Add(row);
            }
        }

        private void OnConvertClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (sender is Button b && b.Tag is string path && TopLevel.GetTopLevel(this) is Window owner)
            {
                new ConvertDiskWindow(path).ShowDialog(owner);
            }
        }
    }
}
