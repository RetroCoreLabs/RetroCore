//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

using RetroIO.Storage.Formats.Images;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Converts one hard-disk image between raw (.img, .hdd) and fixed VHD (.vhd) into a new file.
    /// Opened by the Convert... button beside a hard-disk drive on the settings window's Media page.
    /// </summary>
    /// <remarks>
    /// <para>Only Avalonia controls live here. The conversion is RetroIO's
    /// <see cref="DiskImageConverter"/>, the same code as the <c>disk.convert</c> command and
    /// RetroCommander: it always writes a new file, never changes the source, and refuses by name
    /// when the new file exists or the source is not a usable image.</para>
    /// <para>The direction comes from what the file holds, not its name. For raw to VHD the disk
    /// shape (cylinders, heads, sectors per track) is read from the partition table or boot sector
    /// and shown filled in; it can be changed, and must be filled in when the disk does not say.</para>
    /// <para>Control names, for tests: <c>convert-target</c>, <c>convert-cylinders</c>,
    /// <c>convert-heads</c>, <c>convert-sectors</c>, <c>convert-problem</c>, <c>convert-go</c>.</para>
    /// </remarks>
    public sealed class ConvertDiskWindow : Window
    {
        private readonly string _source;
        private readonly bool _sourceIsVhd;
        private readonly TextBox _target = new TextBox { Name = "convert-target" };
        private readonly TextBox _cylinders = new TextBox { Name = "convert-cylinders", Width = 80 };
        private readonly TextBox _heads = new TextBox { Name = "convert-heads", Width = 60 };
        private readonly TextBox _sectors = new TextBox { Name = "convert-sectors", Width = 60 };
        private readonly TextBlock _problem = new TextBlock { Name = "convert-problem", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        private readonly StackPanel _shape = new StackPanel { Spacing = 4 };

        /// <summary>
        /// Builds the window for one disk image.
        /// </summary>
        /// <param name="source">
        /// The disk image to convert.
        /// </param>
        public ConvertDiskWindow(string source)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            Title = "Convert disk image";
            Width = 560;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Themes.ThemeBrushes.WindowBackground;
            _problem.Foreground = Themes.ThemeBrushes.Error;

            StackPanel body = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
            body.Children.Add(Text("Disk image: " + source, Themes.ThemeBrushes.PrimaryText));

            string direction;
            bool usable = true;
            try
            {
                _sourceIsVhd = DiskImageConverter.IsFixedVhd(source);
                direction = _sourceIsVhd
                    ? "This is a fixed VHD. It becomes a raw image: the same disk bytes without the 512-byte VHD footer."
                    : "This is a raw image. It becomes a fixed VHD: the same disk bytes followed by a 512-byte VHD footer.";
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException)
            {
                usable = false;
                direction = string.Empty;
                _problem.Text = ex.Message;
            }
            body.Children.Add(Text(direction, Themes.ThemeBrushes.SecondaryText));

            body.Children.Add(Text("New file:", Themes.ThemeBrushes.PrimaryText));
            _target.Text = Path.ChangeExtension(source, _sourceIsVhd ? ".img" : ".vhd");
            body.Children.Add(_target);

            _shape.Children.Add(Text("Disk shape (written into the VHD footer):", Themes.ThemeBrushes.PrimaryText));
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(Text("Cylinders", Themes.ThemeBrushes.PrimaryText));
            row.Children.Add(_cylinders);
            row.Children.Add(Text("Heads", Themes.ThemeBrushes.PrimaryText));
            row.Children.Add(_heads);
            row.Children.Add(Text("Sectors per track", Themes.ThemeBrushes.PrimaryText));
            row.Children.Add(_sectors);
            _shape.Children.Add(row);
            string note;
            if (usable && !_sourceIsVhd && DiskImageConverter.TryDetectGeometry(source, out DiskGeometry g))
            {
                _cylinders.Text = g.Cylinders.ToString(CultureInfo.InvariantCulture);
                _heads.Text = g.Heads.ToString(CultureInfo.InvariantCulture);
                _sectors.Text = g.SectorsPerTrack.ToString(CultureInfo.InvariantCulture);
                note = "Read from the disk's partition table or boot sector. Change it if you know better.";
            }
            else
            {
                note = "The disk has no partition table or boot sector that gives its shape. Fill it in.";
            }
            _shape.Children.Add(Text(note, Themes.ThemeBrushes.SecondaryText));
            _shape.IsVisible = usable && !_sourceIsVhd;
            body.Children.Add(_shape);
            body.Children.Add(_problem);

            Button go = new Button { Name = "convert-go", Content = "Convert", IsEnabled = usable };
            Button cancel = new Button { Content = "Cancel" };
            go.Click += OnConvertClick;
            cancel.Click += OnCancelClick;
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(go);
            buttons.Children.Add(cancel);
            body.Children.Add(buttons);
            Content = body;
        }

        /// <summary>
        /// Gets the file the conversion wrote, or <c>null</c> when nothing was written.
        /// </summary>
        public string? CreatedPath { get; private set; }

        /// <summary>
        /// Runs the conversion with what the window shows; a problem is shown in the window.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the new file was written.
        /// </returns>
        public bool TryConvert()
        {
            _problem.Text = string.Empty;
            string target = _target.Text ?? string.Empty;
            if (target.Length == 0)
            {
                _problem.Text = "Name the new file.";
                return false;
            }
            try
            {
                if (_sourceIsVhd)
                {
                    DiskImageConverter.FixedVhdToRaw(_source, target);
                }
                else
                {
                    if (!int.TryParse(_cylinders.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) || c < 1 || c > 65535
                        || !int.TryParse(_heads.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) || h < 1 || h > 255
                        || !int.TryParse(_sectors.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) || s < 1 || s > 255)
                    {
                        _problem.Text = "Fill in cylinders (1-65535), heads (1-255) and sectors per track (1-255).";
                        return false;
                    }
                    DiskImageConverter.RawToFixedVhd(_source, target, new DiskGeometry(c, h, s));
                }
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                _problem.Text = ex.Message;
                return false;
            }
            CreatedPath = target;
            return true;
        }

        private static TextBlock Text(string text, Avalonia.Media.IBrush brush)
        {
            return new TextBlock { Text = text, Foreground = brush, TextWrapping = Avalonia.Media.TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        }

        private void OnConvertClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (TryConvert())
            {
                Close();
            }
        }

        private void OnCancelClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            Close();
        }
    }
}
