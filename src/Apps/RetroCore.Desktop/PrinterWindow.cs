//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using RetroCore.Abstractions.Printing;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Machine-agnostic printer window: the printed pages drawn at their real paper size, page by
    /// page with zoom, and the plain text the printer received, for any printer a machine exposes
    /// through <see cref="IPrinterMachine"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>Pages tab.</b> For a printer on a port (<see cref="PortPrinter"/>) the window draws
    /// the page model: the finished pages, then the page still being printed, updated while the
    /// guest prints (<see cref="PortPrinter.PagesChanged"/>). Paging and zoom are the shared
    /// <see cref="PrinterPageBrowser"/>; the drawing is <see cref="PrinterPageView"/>. A note says
    /// when the text is drawn in the Courier stand-in instead of the printer's own font.</para>
    /// <para><b>Text tab.</b> The text view stays: it is the quickest way to read or copy what a
    /// program printed, and it is all a printer that is not on a port shows.</para>
    /// <para><b>Save as PDF</b> writes the drawn pages with the shared PDF writer
    /// (<see cref="PrinterPdf"/>), so the file holds what the window shows.</para>
    /// <para>The printer events come on the machine's thread; the window copies the pages
    /// (<see cref="PortPrinter.CopyPages"/>, <see cref="PortPrinter.SnapshotPageInProgress"/>) on the
    /// UI thread and draws only copies.</para>
    /// </remarks>
    public sealed class PrinterWindow : Window
    {
        // ── Fields ──

        /// <summary>
        /// The printer-capable machine, or <c>null</c> when none/not printer-capable.
        /// </summary>
        private readonly IPrinterMachine? _machine;

        /// <summary>
        /// Selector across the machine's printer devices (hidden when there is only one).
        /// </summary>
        private readonly ComboBox _deviceBox;

        /// <summary>
        /// The captured-text view (monospaced, read-only, scrollable).
        /// </summary>
        private readonly TextBox _output;

        /// <summary>
        /// Status line at the bottom.
        /// </summary>
        private readonly TextBlock _status;

        // The pages tab: the drawn page, its paging and zoom, and the labels around it.
        private readonly PrinterPageBrowser _browser = new PrinterPageBrowser();
        private readonly PrinterPageView _pageView = new PrinterPageView();
        private readonly TextBlock _pageLabel;
        private readonly TextBlock _zoomLabel;
        private readonly TextBlock _standInNote;
        private readonly TextBlock _noPages;
        private readonly Button _previous;
        private readonly Button _next;
        private readonly Button _zoomOut;
        private readonly Button _zoomIn;

        // Reused for every copy of the finished pages.
        private readonly List<PrinterPage> _finished = new List<PrinterPage>();

        /// <summary>
        /// The device currently shown, so we can unsubscribe its line event on switch/close.
        /// </summary>
        private IPrinterDevice? _current;

        // The device shown, when it is a printer on a port with pages; null otherwise.
        private PortPrinter? _currentPort;

        // 1 while a page refresh is posted to the UI thread and has not run yet, so a burst of
        // printer events posts one refresh.
        private int _pagesRefreshPosted;

        // ── Constructors ──

        /// <summary>
        /// Builds the printer window for the given machine.
        /// </summary>
        /// <param name="machine">
        /// The attached machine's printer capability, or <c>null</c> when it has none.
        /// </param>
        public PrinterWindow(IPrinterMachine? machine)
        {
            _machine = machine;

            Title = "Printer";
            Width = 760;
            Height = 820;

            _deviceBox = new ComboBox
            {
                MinWidth = 260,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _deviceBox.SelectionChanged += OnDeviceSelected;

            Button refresh = new Button { Content = "Refresh" };
            refresh.Click += OnRefreshClicked;

            StackPanel top = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(12, 12, 12, 6),
            };
            top.Children.Add(new TextBlock { Text = "Printer:", Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center });
            top.Children.Add(_deviceBox);
            top.Children.Add(refresh);

            // ── Pages tab ──
            _previous = new Button { Content = "Previous page" };
            _previous.Click += OnPreviousClicked;
            _next = new Button { Content = "Next page" };
            _next.Click += OnNextClicked;
            _pageLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 170 };
            _zoomOut = new Button { Content = "Zoom out" };
            _zoomOut.Click += OnZoomOutClicked;
            _zoomIn = new Button { Content = "Zoom in" };
            _zoomIn.Click += OnZoomInClicked;
            Button realSize = new Button { Content = "Real size" };
            realSize.Click += OnRealSizeClicked;
            _zoomLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 50 };

            StackPanel pagingBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(0, 6, 0, 6),
            };
            pagingBar.Children.Add(_previous);
            pagingBar.Children.Add(_pageLabel);
            pagingBar.Children.Add(_next);
            pagingBar.Children.Add(new Border { Width = 16 });
            pagingBar.Children.Add(_zoomOut);
            pagingBar.Children.Add(_zoomLabel);
            pagingBar.Children.Add(_zoomIn);
            pagingBar.Children.Add(realSize);

            _standInNote = new TextBlock
            {
                Foreground = Themes.ThemeBrushes.Warning,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6),
                IsVisible = false,
            };

            _noPages = new TextBlock
            {
                Foreground = MutedBrush,
                Margin = new Thickness(0, 12, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            };

            _pageView.HorizontalAlignment = HorizontalAlignment.Center;
            _pageView.VerticalAlignment = VerticalAlignment.Top;
            Border desk = new Border
            {
                // The desk the sheet lies on is chrome and follows the theme; the sheet itself is
                // white whatever the theme (PrinterPageView).
                Background = Themes.ThemeBrushes.SectionBackground,
                Padding = new Thickness(16),
                Child = _pageView,
            };
            ScrollViewer pageScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = desk,
            };

            DockPanel pagesTab = new DockPanel { Margin = new Thickness(12, 0, 12, 6) };
            DockPanel.SetDock(pagingBar, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(_standInNote, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(_noPages, Avalonia.Controls.Dock.Top);
            pagesTab.Children.Add(pagingBar);
            pagesTab.Children.Add(_standInNote);
            pagesTab.Children.Add(_noPages);
            pagesTab.Children.Add(pageScroll);

            // ── Text tab ──
            _output = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New, monospace"),
                FontSize = 13,
                Background = PaperBrush,
                Foreground = Brushes.Black,
                Margin = new Thickness(12, 6, 12, 6),
                VerticalAlignment = VerticalAlignment.Stretch,
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_output, ScrollBarVisibility.Auto);
            ScrollViewer.SetVerticalScrollBarVisibility(_output, ScrollBarVisibility.Auto);

            TabControl tabs = new TabControl { Margin = new Thickness(12, 0, 12, 0) };
            tabs.Items.Add(new TabItem { Header = "Pages", Content = pagesTab });
            tabs.Items.Add(new TabItem { Header = "Text", Content = _output });

            Button saveText = new Button { Content = "Save as Text…" };
            saveText.Click += OnSaveTextClicked;
            Button savePdf = new Button { Content = "Save as PDF…" };
            savePdf.Click += OnSavePdfClicked;
            Button clear = new Button { Content = "Clear" };
            clear.Click += OnClearClicked;

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(12, 6, 12, 6),
            };
            buttons.Children.Add(saveText);
            buttons.Children.Add(savePdf);
            buttons.Children.Add(clear);

            _status = new TextBlock
            {
                Foreground = MutedBrush,
                Margin = new Thickness(12, 0, 12, 12),
            };

            DockPanel root = new DockPanel();
            DockPanel.SetDock(top, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(buttons, Avalonia.Controls.Dock.Bottom);
            DockPanel.SetDock(_status, Avalonia.Controls.Dock.Bottom);
            root.Children.Add(top);
            root.Children.Add(_status);
            root.Children.Add(buttons);
            root.Children.Add(tabs);   // fills the remaining space
            Content = root;

            BuildDeviceList();

            if (_machine != null)
            {
                _machine.PrintersChanged += OnPrintersChanged;
            }
            Closed += OnWindowClosed;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the control that draws the page on screen. Exposed for tests.
        /// </summary>
        public PrinterPageView PageView => _pageView;

        /// <summary>
        /// Gets the pages, the page on screen and the zoom. Exposed for tests.
        /// </summary>
        public PrinterPageBrowser Browser => _browser;

        /// <summary>
        /// Gets the stand-in font note shown over the page, empty when none is shown. Exposed for
        /// tests.
        /// </summary>
        public string StandInNote => _standInNote.IsVisible ? _standInNote.Text ?? string.Empty : string.Empty;

        /// <summary>
        /// Gets the line saying which page is on screen. Exposed for tests.
        /// </summary>
        public string PageLabel => _pageLabel.Text ?? string.Empty;

        /// <summary>
        /// Subtle/secondary text.
        /// </summary>
        private static IBrush MutedBrush => Themes.ThemeBrushes.SecondaryText;

        /// <summary>
        /// Paper-like background for the captured text.
        /// </summary>
        // Paper white, deliberately not themed: this is the printed page, not part of the app chrome.
        private static IBrush PaperBrush => new SolidColorBrush(Color.FromRgb(0xF4, 0xF3, 0xEC));

        // ── Public methods ──

        /// <summary>
        /// Copies the printer's pages again and shows them, as a printer event would.
        /// </summary>
        public void RefreshPagesNow()
        {
            Interlocked.Exchange(ref _pagesRefreshPosted, 0);
            PortPrinter? port = _currentPort;
            if (port == null)
            {
                _finished.Clear();
                _browser.Update(_finished, null);
            }
            else
            {
                port.CopyPages(_finished);
                _browser.Update(_finished, port.SnapshotPageInProgress());
            }
            ShowBrowserState();
        }

        /// <summary>
        /// Shows the next page.
        /// </summary>
        public void ShowNextPage()
        {
            if (_browser.Next())
            {
                ShowBrowserState();
            }
        }

        /// <summary>
        /// Shows the previous page.
        /// </summary>
        public void ShowPreviousPage()
        {
            if (_browser.Previous())
            {
                ShowBrowserState();
            }
        }

        /// <summary>
        /// Zooms in one step.
        /// </summary>
        public void ZoomIn()
        {
            if (_browser.ZoomIn())
            {
                ShowBrowserState();
            }
        }

        /// <summary>
        /// Zooms out one step.
        /// </summary>
        public void ZoomOut()
        {
            if (_browser.ZoomOut())
            {
                ShowBrowserState();
            }
        }

        /// <summary>
        /// Builds the PDF that Save as PDF writes: the drawn pages, or the text view for a printer
        /// without pages.
        /// </summary>
        /// <returns>
        /// The PDF bytes, or null when no printer is shown.
        /// </returns>
        public byte[]? BuildPdf()
        {
            if (_current == null)
            {
                return null;
            }
            if (_currentPort != null)
            {
                RefreshPagesNow();
                if (_browser.PageCount > 0)
                {
                    return PrinterPdf.Build(_browser.Pages);
                }
            }
            return _current.ToPdf();
        }

        // ── Private methods ──

        /// <summary>
        /// Rebuild the printer device dropdown from the machine's current printers.
        /// </summary>
        private void BuildDeviceList()
        {
            UnsubscribeCurrent();
            _deviceBox.Items.Clear();

            IReadOnlyList<IPrinterDevice> printers = _machine?.Printers ?? System.Array.Empty<IPrinterDevice>();
            for (int i = 0; i < printers.Count; i++)
            {
                _deviceBox.Items.Add(new PrinterItem(printers[i]));
            }

            // Only show the selector when there is a choice to make.
            _deviceBox.IsVisible = printers.Count > 1;

            if (printers.Count > 0)
            {
                _deviceBox.SelectedIndex = 0;   // triggers OnDeviceSelected → ReloadOutput
            }
            else
            {
                _current = null;
                _currentPort = null;
                _output.Text = string.Empty;
                RefreshPagesNow();
                _status.Text = _machine == null
                    ? "This machine has no printer."
                    : "No printer attached. Attach one from the IEC Devices window (e.g. printer-mps803 at device 4).";
            }
        }

        /// <summary>
        /// Handle the printer-device selection changing.
        /// </summary>
        /// <param name="sender">
        /// The device combo box.
        /// </param>
        /// <param name="e">
        /// Selection change data.
        /// </param>
        private void OnDeviceSelected(object? sender, SelectionChangedEventArgs e)
        {
            UnsubscribeCurrent();
            if (_deviceBox.SelectedItem is PrinterItem item)
            {
                _current = item.Device;
                _current.LinePrinted += OnLinePrinted;
                _currentPort = item.Device as PortPrinter;
                if (_currentPort != null)
                {
                    _currentPort.PagesChanged += OnPagesChanged;
                }
                ReloadOutput();
                RefreshPagesNow();
            }
        }

        /// <summary>
        /// Reload the full captured text of the current device into the view.
        /// </summary>
        private void ReloadOutput()
        {
            if (_current == null)
            {
                _output.Text = string.Empty;
                return;
            }
            _output.Text = _current.GetText();
            _status.Text = _current.Name + " — " + _current.Lines.Count + " line(s).";
        }

        // Puts the browser's page, zoom and labels on screen.
        private void ShowBrowserState()
        {
            PrinterPage? page = _browser.CurrentPage;
            _pageView.SetZoom(_browser.Zoom);
            _pageView.SetPage(page);
            _pageLabel.Text = _browser.PageLabel;
            _zoomLabel.Text = _browser.ZoomLabel;
            _previous.IsEnabled = _browser.CanGoPrevious;
            _next.IsEnabled = _browser.CanGoNext;
            _zoomOut.IsEnabled = _browser.CanZoomOut;
            _zoomIn.IsEnabled = _browser.CanZoomIn;

            string note = PrinterPageDrawing.StandInNote(page);
            _standInNote.Text = note;
            _standInNote.IsVisible = note.Length > 0;

            if (page != null)
            {
                _noPages.IsVisible = false;
            }
            else
            {
                _noPages.IsVisible = true;
                _noPages.Text = _current == null
                    ? "No printer."
                    : _currentPort == null
                        ? "This printer keeps text only; see the Text tab."
                        : "Nothing printed yet. Pages show here while the machine prints.";
            }
        }

        /// <summary>
        /// Append a freshly printed line as it arrives, on the UI thread.
        /// </summary>
        /// <param name="line">
        /// The completed line.
        /// </param>
        private void OnLinePrinted(string line)
        {
            Dispatcher.UIThread.Post(ReloadOutput);
        }

        // A printer event on the machine's thread: one refresh is posted to the UI thread for a
        // burst of them.
        private void OnPagesChanged(PortPrinter printer)
        {
            if (Interlocked.Exchange(ref _pagesRefreshPosted, 1) == 0)
            {
                Dispatcher.UIThread.Post(RefreshPagesNow);
            }
        }

        /// <summary>
        /// Rebuild the device list when the machine's printer set changes.
        /// </summary>
        private void OnPrintersChanged()
        {
            Dispatcher.UIThread.Post(BuildDeviceList);
        }

        /// <summary>
        /// Stop listening to the currently shown device's events.
        /// </summary>
        private void UnsubscribeCurrent()
        {
            if (_current != null)
            {
                _current.LinePrinted -= OnLinePrinted;
            }
            if (_currentPort != null)
            {
                _currentPort.PagesChanged -= OnPagesChanged;
            }
        }

        // The window closes: it stops listening to the machine and the printer.
        private void OnWindowClosed(object? sender, System.EventArgs e)
        {
            if (_machine != null)
            {
                _machine.PrintersChanged -= OnPrintersChanged;
            }
            UnsubscribeCurrent();
        }

        private void OnRefreshClicked(object? sender, RoutedEventArgs e)
        {
            ReloadOutput();
            RefreshPagesNow();
        }

        private void OnPreviousClicked(object? sender, RoutedEventArgs e) => ShowPreviousPage();

        private void OnNextClicked(object? sender, RoutedEventArgs e) => ShowNextPage();

        private void OnZoomOutClicked(object? sender, RoutedEventArgs e) => ZoomOut();

        private void OnZoomInClicked(object? sender, RoutedEventArgs e) => ZoomIn();

        private void OnRealSizeClicked(object? sender, RoutedEventArgs e)
        {
            _browser.ZoomToRealSize();
            ShowBrowserState();
        }

        /// <summary>
        /// Save the current printer's captured text to a .txt file.
        /// </summary>
        /// <param name="sender">
        /// The Save-as-Text button.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private async void OnSaveTextClicked(object? sender, RoutedEventArgs e)
        {
            if (_current == null)
            {
                return;
            }
            string? path = await PickSavePath("Save printer output as text", "printer.txt",
                "Text files", new[] { "*.txt" });
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            try
            {
                File.WriteAllText(path, _current.GetText());
                _status.Text = "Saved text to " + path;
            }
            catch (IOException ex)
            {
                _status.Text = "Save failed: " + ex.Message;
            }
        }

        /// <summary>
        /// Save the current printer's pages to a PDF file.
        /// </summary>
        /// <param name="sender">
        /// The Save-as-PDF button.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private async void OnSavePdfClicked(object? sender, RoutedEventArgs e)
        {
            if (_current == null)
            {
                return;
            }
            string? path = await PickSavePath("Save printer output as PDF", "printer.pdf",
                "PDF files", new[] { "*.pdf" });
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            byte[]? pdf = BuildPdf();
            if (pdf == null)
            {
                return;
            }
            try
            {
                File.WriteAllBytes(path, pdf);
                _status.Text = "Saved PDF to " + path;
            }
            catch (IOException ex)
            {
                _status.Text = "Save failed: " + ex.Message;
            }
        }

        /// <summary>
        /// Clear the current printer's captured output.
        /// </summary>
        /// <param name="sender">
        /// The Clear button.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnClearClicked(object? sender, RoutedEventArgs e)
        {
            if (_current == null)
            {
                return;
            }
            _current.Clear();
            ReloadOutput();
            RefreshPagesNow();
            _status.Text = "Cleared.";
        }

        /// <summary>
        /// Opens a save-file picker and returns the chosen local path, or <c>null</c>
        /// when cancelled or the target has no local path.
        /// </summary>
        /// <param name="title">
        /// Dialog title.
        /// </param>
        /// <param name="suggestedName">
        /// Default file name.
        /// </param>
        /// <param name="filterName">
        /// File-type filter label.
        /// </param>
        /// <param name="patterns">
        /// File-type glob patterns.
        /// </param>
        /// <returns>
        /// The chosen local path, or <c>null</c>.
        /// </returns>
        private async Task<string?> PickSavePath(string title, string suggestedName, string filterName, string[] patterns)
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedName,
                FileTypeChoices = new[] { new FilePickerFileType(filterName) { Patterns = patterns } },
            });
            return file?.TryGetLocalPath();
        }

        // ── Nested types ──

        /// <summary>
        /// Wraps an <see cref="IPrinterDevice"/> for display in the combo box (its <c>ToString</c> is the name).
        /// </summary>
        private sealed class PrinterItem
        {
            /// <summary>
            /// The wrapped printer device.
            /// </summary>
            public readonly IPrinterDevice Device;

            /// <summary>
            /// Initializes a new <see cref="PrinterItem"/>.
            /// </summary>
            /// <param name="device">
            /// The printer device to wrap.
            /// </param>
            public PrinterItem(IPrinterDevice device)
            {
                Device = device;
            }

            /// <summary>
            /// The device name (shown in the combo box).
            /// </summary>
            /// <returns>
            /// The printer name.
            /// </returns>
            public override string ToString()
            {
                return Device.Name;
            }
        }
    }
}
