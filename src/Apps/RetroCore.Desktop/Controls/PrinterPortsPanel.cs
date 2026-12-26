//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

using RetroCore.Abstractions.Printing;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The Printers section of the machine configuration window: for every printer port of the
    /// machine, the printer model and the outputs (raw byte file, PDF folder), and the same
    /// settings as <c>.ini</c> lines.
    /// </summary>
    /// <remarks>
    /// <para>Only Avalonia controls live here. What a setting means, its defaults, the <c>.ini</c>
    /// line and how it is applied are in the shared <see cref="PrinterPortSettings"/>, the same code
    /// the <c>machine.print.setup</c> command uses.</para>
    /// <para>The ports shown are the ones the machine has now (on the PC/AT, one per parallel
    /// printer card in a slot and one per serial port set to printer; on the Sun machines ttyb when
    /// it is set to printer; on the Commodore machines one per IEC printer attached); a port a
    /// setting in this window adds shows here after Save. The host keeps the saved settings of a
    /// port that is not shown (<see cref="PrinterPortSettings.Merge"/>), and gives them back when
    /// the port comes (<see cref="PrinterSettingsKeeper"/>).</para>
    /// <para>Control names, for tests and automation, with PORT the port id: the model dropdown
    /// <c>printer-PORT-model</c>, the title <c>printer-PORT-title</c>, the raw file tick box
    /// <c>printer-PORT-raw</c> and its path <c>printer-PORT-raw-file</c>, the PDF folder tick box
    /// <c>printer-PORT-pdf</c> and its path <c>printer-PORT-pdf-folder</c>, and the
    /// <c>.ini</c> lines <c>printer-ini-line</c>.</para>
    /// </remarks>
    public sealed class PrinterPortsPanel : StackPanel
    {
        // ── Fields ──

        private readonly List<PortEditor> _editors = new List<PortEditor>();

        private readonly SelectableTextBlock _iniLine = new SelectableTextBlock
        {
            Name = "printer-ini-line",
            FontFamily = UiParts.MonoFont,
            TextWrapping = TextWrapping.Wrap,
        };

        // ── Constructors ──

        /// <summary>
        /// Builds the section for a machine's printer ports.
        /// </summary>
        /// <param name="machine">
        /// The machine, for its printer ports.
        /// </param>
        /// <param name="saved">
        /// The saved settings, or null when none were saved; a port without saved settings shows
        /// what it has now.
        /// </param>
        /// <param name="catalogue">
        /// The printer models.
        /// </param>
        public PrinterPortsPanel(IPrinterPortMachine machine, IReadOnlyList<PrinterPortSettings>? saved, PrinterModelCatalogue catalogue)
        {
            Spacing = 8;
            IReadOnlyList<PortPrinter> ports = machine.PrinterPorts;
            if (ports.Count == 0)
            {
                Children.Add(new TextBlock
                {
                    Name = "printer-none",
                    Text = PrinterPortSettings.NoPortsHelp,
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                });
                return;
            }
            Children.Add(new TextBlock
            {
                Text = "Every printer also shows its text in the Printer window. A print job ends on the printer's own end (the plain text printer: a form feed), when the port is closed, or after "
                    + (PortPrinter.DefaultIdleMilliseconds / 1000) + " seconds without a byte. A path that is not a full path is taken from the machine's folder.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });
            for (int i = 0; i < ports.Count; i++)
            {
                PrinterPortSettings start = SavedFor(saved, ports[i].PortId) ?? PrinterPortSettings.FromPrinter(ports[i], catalogue);
                Children.Add(BuildPort(ports[i], start, catalogue));
            }
            Children.Add(new TextBlock
            {
                Text = "The same printer settings, as lines of a startup script:",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });
            Children.Add(_iniLine);
            UpdateIniLine();
        }

        // ── Properties ──

        /// <summary>
        /// Gets the number of printer ports shown.
        /// </summary>
        public int PortCount => _editors.Count;

        /// <summary>
        /// Gets the settings shown, as the lines of an <c>.ini</c> startup script (the same text
        /// the panel shows under its ports), for the settings window's <c>.ini</c> page.
        /// </summary>
        public string IniText => _iniLine.Text ?? string.Empty;

        // ── Public methods ──

        /// <summary>
        /// Reads the settings the controls show.
        /// </summary>
        /// <returns>
        /// One entry per port, in the order shown.
        /// </returns>
        public List<PrinterPortSettings> Read()
        {
            List<PrinterPortSettings> list = new List<PrinterPortSettings>(_editors.Count);
            for (int i = 0; i < _editors.Count; i++)
            {
                list.Add(_editors[i].Read());
            }
            return list;
        }

        // ── Private methods ──

        // The saved settings of a port, or null.
        private static PrinterPortSettings? SavedFor(IReadOnlyList<PrinterPortSettings>? saved, string port)
        {
            if (saved == null) return null;
            for (int i = 0; i < saved.Count; i++)
            {
                if (string.Equals(saved[i].Port, port, StringComparison.OrdinalIgnoreCase))
                {
                    return saved[i].Copy();
                }
            }
            return null;
        }

        // One bordered panel: the port's name, its model dropdown and its two outputs.
        private Border BuildPort(PortPrinter port, PrinterPortSettings start, PrinterModelCatalogue catalogue)
        {
            string prefix = "printer-" + port.PortId;
            StackPanel panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(new TextBlock
            {
                Name = prefix + "-title",
                Text = port.Name + " (" + port.PortId + ")",
                Foreground = Themes.ThemeBrushes.Accent,
                FontWeight = FontWeight.Bold,
                TextWrapping = TextWrapping.Wrap,
            });

            // The models that can be on this port's cable.
            List<PrinterModelInfo> models = catalogue.ModelsFor(port.Connection);
            List<OptionChoiceCombo.OptionChoice> choices = new List<OptionChoiceCombo.OptionChoice>(models.Count);
            for (int i = 0; i < models.Count; i++)
            {
                PrinterModelAttribute identity = models[i].Identity;
                choices.Add(new OptionChoiceCombo.OptionChoice(identity.Id, identity.Description, identity.Name));
            }
            ComboBox model = OptionChoiceCombo.BuildFromChoices(choices, start.Model);
            model.Name = prefix + "-model";
            model.IsEnabled = !port.ModelFixed;
            model.SelectionChanged += (_, _) => UpdateIniLine();
            panel.Children.Add(Row("Printer model", model));
            if (port.ModelFixed)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "The printer is part of this port, so its model cannot be changed.",
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                });
            }

            CheckBox raw = new CheckBox
            {
                Name = prefix + "-raw",
                Content = "Raw file: the exact bytes the guest sent, appended job by job",
                IsChecked = start.Raw,
            };
            TextBox rawFile = new TextBox
            {
                Name = prefix + "-raw-file",
                Text = start.RawFile,
                MinWidth = 320,
                PlaceholderText = "Printouts\\" + PdfFolderPrintOutput.FilePrefix(port.MachineName, port.PortId) + ".prn",
            };
            raw.IsCheckedChanged += (_, _) => UpdateIniLine();
            rawFile.TextChanged += (_, _) => UpdateIniLine();
            panel.Children.Add(raw);
            panel.Children.Add(PathRow(rawFile, false));

            CheckBox pdf = new CheckBox
            {
                Name = prefix + "-pdf",
                Content = "PDF folder: one PDF file per print job, " + PdfFolderPrintOutput.FilePrefix(port.MachineName, port.PortId) + "-NNNN.pdf",
                IsChecked = start.Pdf,
            };
            TextBox pdfFolder = new TextBox
            {
                Name = prefix + "-pdf-folder",
                Text = start.PdfFolder,
                MinWidth = 320,
                PlaceholderText = PdfFolderPrintOutput.DefaultFolderName,
            };
            pdf.IsCheckedChanged += (_, _) => UpdateIniLine();
            pdfFolder.TextChanged += (_, _) => UpdateIniLine();
            panel.Children.Add(pdf);
            panel.Children.Add(PathRow(pdfFolder, true));

            _editors.Add(new PortEditor(port.PortId, model, raw, rawFile, pdf, pdfFolder));
            return new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                Child = panel,
            };
        }

        // A label and a control side by side.
        private static StackPanel Row(string label, Control control)
        {
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = Themes.ThemeBrushes.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 100,
            });
            row.Children.Add(control);
            return row;
        }

        // A path box with a Browse button that picks a folder or a file to save to.
        private StackPanel PathRow(TextBox path, bool folder)
        {
            Button browse = new Button { Content = "Browse…" };
            browse.Click += async (_, _) =>
            {
                IStorageProvider? storage = TopLevel.GetTopLevel(this)?.StorageProvider;
                if (storage == null) return;
                string? local = null;
                if (folder)
                {
                    IReadOnlyList<IStorageFolder> picked = await storage.OpenFolderPickerAsync(
                        new FolderPickerOpenOptions { AllowMultiple = false, Title = "Folder for the PDF files" });
                    if (picked != null && picked.Count > 0) local = picked[0].TryGetLocalPath();
                }
                else
                {
                    IStorageFile? picked = await storage.SaveFilePickerAsync(
                        new FilePickerSaveOptions { Title = "File for the raw printer bytes", DefaultExtension = "prn", ShowOverwritePrompt = false });
                    if (picked != null) local = picked.TryGetLocalPath();
                }
                if (!string.IsNullOrEmpty(local)) path.Text = local;
            };
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(24, 0, 0, 0) };
            row.Children.Add(path);
            row.Children.Add(browse);
            return row;
        }

        // Shows every port's settings as .ini lines.
        private void UpdateIniLine()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _editors.Count; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(_editors[i].Read().ToIniLine());
            }
            _iniLine.Text = sb.ToString();
        }

        // ── Nested types ──

        // The controls of one port.
        private sealed class PortEditor
        {
            private readonly string _port;
            private readonly ComboBox _model;
            private readonly CheckBox _raw;
            private readonly TextBox _rawFile;
            private readonly CheckBox _pdf;
            private readonly TextBox _pdfFolder;

            public PortEditor(string port, ComboBox model, CheckBox raw, TextBox rawFile, CheckBox pdf, TextBox pdfFolder)
            {
                _port = port;
                _model = model;
                _raw = raw;
                _rawFile = rawFile;
                _pdf = pdf;
                _pdfFolder = pdfFolder;
            }

            // The settings the controls show.
            public PrinterPortSettings Read()
            {
                return new PrinterPortSettings
                {
                    Port = _port,
                    Model = OptionChoiceCombo.ReadValue(_model),
                    Raw = _raw.IsChecked == true,
                    RawFile = (_rawFile.Text ?? string.Empty).Trim(),
                    Pdf = _pdf.IsChecked == true,
                    PdfFolder = (_pdfFolder.Text ?? string.Empty).Trim(),
                };
            }
        }
    }
}
