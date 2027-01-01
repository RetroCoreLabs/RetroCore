//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>The parts of <see cref="BusDetailPanel"/>.</summary>
    public enum BusDetailPart
    {
        /// <summary>What was done, step by step.</summary>
        Steps,

        /// <summary>The bytes.</summary>
        Bytes,

        /// <summary>Every record of it.</summary>
        Records,

        /// <summary>The lines of the bus, for a bus whose lines are recorded by name.</summary>
        Lines,
    }

    /// <summary>
    /// All that is known of one transfer: what was done step by step with the bytes of each step, all its bytes,
    /// every record, and the lines. A line of the story that stands for many transfers shows those first.
    /// </summary>
    public sealed class BusDetailPanel : UserControl
    {
        /// <summary>How many records it shows at most; the file of Save holds them all.</summary>
        public const int MostRecords = 1000;

        /// <summary>How many steps it shows at most: a file read block by block can have thousands.</summary>
        public const int MostSteps = 200;

        private readonly BusMemberColours _colours;

        private readonly TextBlock _title;
        private readonly TextBlock _facts;
        private readonly Border _causeBox;
        private readonly TextBlock _cause;
        private readonly Button _back;
        private readonly Button[] _choices = new Button[4];
        private readonly StackPanel _choiceRow;
        private readonly StackPanel _steps = new StackPanel { Spacing = 2 };
        private readonly TextBlock _moreSteps;
        private readonly ScrollViewer _stepsScroll;
        private readonly BusBytesPanel _bytes = new BusBytesPanel();
        private readonly ListBox _records;
        private readonly TextBlock _recordsNote;
        private readonly Grid _recordsPart;
        private readonly BusLinesPanel _lines;
        private readonly ListBox _group;
        private readonly List<StepView> _stepViews = new List<StepView>();
        private readonly List<string> _groupTexts = new List<string>();
        private readonly List<int> _groupIds = new List<int>();
        private BusTransferRow? _row;
        private BusStoryLine? _groupLine;
        private BusDetailPart _part;
        private int _firstChange;
        private int _wantedChange;
        private bool _readAgain = true;
        private bool _hasLines;

        /// <summary>A transfer of the group was chosen, or the way back to the group; 0 for the group.</summary>
        /// <param name="id">Its number.</param>
        public delegate void TransferAsked(int id);

        /// <summary>Raised when the user goes from the group to one of its transfers, or back.</summary>
        public event TransferAsked? TransferWanted;

        /// <summary>Something has to be read from the machine, or the panel is to close.</summary>
        public delegate void Asked();

        /// <summary>Raised when another part is chosen, so that it must be read.</summary>
        public event Asked? ReadWanted;

        /// <summary>Raised when the user closes the panel.</summary>
        public event Asked? CloseWanted;

        /// <summary>Makes an empty panel.</summary>
        /// <param name="colours">The colours of the devices, for the drawing of the lines.</param>
        public BusDetailPanel(BusMemberColours colours)
        {
            _colours = colours;
            _title = UiParts.Text(string.Empty, size: 15, bold: true);
            _title.TextWrapping = TextWrapping.Wrap;
            _title.TextTrimming = TextTrimming.None;
            _facts = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _facts.TextWrapping = TextWrapping.Wrap;
            _facts.TextTrimming = TextTrimming.None;
            StackPanel words = new StackPanel { Spacing = 2 };
            words.Children.Add(_title);
            words.Children.Add(_facts);
            _back = UiParts.IconOnlyButton(LineIcons.ChevronLeft, "Back to all transfers of this line");
            _back.VerticalAlignment = VerticalAlignment.Top;
            _back.Click += (_, _) => TransferWanted?.Invoke(0);
            Button close = UiParts.IconOnlyButton(LineIcons.Close, "Close the details (Esc)");
            close.VerticalAlignment = VerticalAlignment.Top;
            close.Click += (_, _) => CloseWanted?.Invoke();
            Grid head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
            Grid.SetColumn(words, 1);
            Grid.SetColumn(close, 2);
            head.Children.Add(_back);
            head.Children.Add(words);
            head.Children.Add(close);

            _cause = UiParts.Text(string.Empty, "ErrorPanelTextBrush");
            _cause.TextWrapping = TextWrapping.Wrap;
            _cause.TextTrimming = TextTrimming.None;
            Grid causeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
            Grid.SetColumn(_cause, 1);
            causeRow.Children.Add(UiParts.Icon(LineIcons.WarningSign, "ErrorPanelTextBrush"));
            causeRow.Children.Add(_cause);
            _causeBox = new Border { Child = causeRow, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8) };
            UiParts.Themed(_causeBox, Border.BackgroundProperty, "ErrorPanelBackgroundBrush");
            UiParts.Themed(_causeBox, Border.BorderBrushProperty, "ErrorPanelBorderBrush");

            _choiceRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            string[] tips = { "What was done, step by step", "The bytes, as numbers and as letters", "Every record of this transfer, in order", "The lines of the bus while it went on" };
            for (int i = 0; i < _choices.Length; i++)
            {
                BusDetailPart part = (BusDetailPart)i;
                Button button = new Button { Content = part.ToString(), MinWidth = 0 };
                button.Classes.Add("list-choice");
                ToolTip.SetTip(button, tips[i]);
                button.Click += (_, _) => Part = part;
                _choices[i] = button;
                _choiceRow.Children.Add(button);
            }

            _moreSteps = UiParts.Text(string.Empty, "SecondaryTextBrush");
            _moreSteps.IsVisible = false;
            StackPanel stepsPart = new StackPanel { Spacing = 4 };
            stepsPart.Children.Add(_steps);
            stepsPart.Children.Add(_moreSteps);
            _stepsScroll = new ScrollViewer { Content = stepsPart };
            _bytes.Switched += AskToRead;
            _lines = new BusLinesPanel(colours);
            _lines.PartWanted += first => { _wantedChange = first; AskToRead(); };
            _records = PlainList(11, true);
            AutomationProperties.SetName(_records, "Records of the transfer");
            _recordsNote = UiParts.Text(string.Empty, "SecondaryTextBrush", 11);
            _recordsPart = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
            Grid.SetRow(_records, 1);
            _recordsPart.Children.Add(_recordsNote);
            _recordsPart.Children.Add(_records);
            _group = PlainList(13, false);
            AutomationProperties.SetName(_group, "Transfers of this line");
            _group.SelectionChanged += OnGroupChosen;

            Grid body = new Grid();
            body.Children.Add(_stepsScroll);
            body.Children.Add(_bytes);
            body.Children.Add(_recordsPart);
            body.Children.Add(_lines);
            body.Children.Add(_group);
            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), RowSpacing = 8 };
            Control[] parts = { head, _causeBox, _choiceRow, body };
            for (int i = 0; i < parts.Length; i++)
            {
                Grid.SetRow(parts[i], i);
                root.Children.Add(parts[i]);
            }
            Content = root;
            Draw();
        }

        /// <summary>Gets or sets which part is shown.</summary>
        public BusDetailPart Part
        {
            get => _part;
            set
            {
                if (_part != value)
                {
                    _part = value;
                    AskToRead();
                }
            }
        }

        /// <summary>Gets the transfer that is shown; 0 when it is a group or nothing.</summary>
        public int TransferId => _row?.Id ?? 0;

        /// <summary>Gets the heading.</summary>
        public string Title => _title.Text ?? string.Empty;

        /// <summary>Gets the row under the heading.</summary>
        public string Facts => _facts.Text ?? string.Empty;

        /// <summary>Gets what the red box says; empty when it is not there.</summary>
        public string CauseText => _causeBox.IsVisible ? _cause.Text ?? string.Empty : string.Empty;

        /// <summary>Gets the steps in words.</summary>
        public IReadOnlyList<string> StepTexts
        {
            get
            {
                string[] texts = new string[_stepViews.Count];
                for (int i = 0; i < texts.Length; i++) texts[i] = _stepViews[i].Words;
                return texts;
            }
        }

        /// <summary>Gets the transfers of the group in words; empty when one transfer is shown.</summary>
        public IReadOnlyList<string> GroupTexts => _group.IsVisible ? _groupTexts : Array.Empty<string>();

        /// <summary>Gets the records in words.</summary>
        public IReadOnlyList<string> RecordTexts => _records.ItemsSource as IReadOnlyList<string> ?? Array.Empty<string>();

        /// <summary>Gets the bytes.</summary>
        public BusBytesPanel BytesPanel => _bytes;

        /// <summary>Gets the drawing of the lines.</summary>
        public BusLinesPanel LinesPanel => _lines;

        /// <summary>Opens or closes the bytes of a step.</summary>
        /// <param name="index">Which step.</param>
        public void OpenStep(int index)
        {
            _stepViews[index].IsOpen = !_stepViews[index].IsOpen;
            AskToRead();
        }

        /// <summary>Gives the bytes shown under a step.</summary>
        /// <param name="index">Which step.</param>
        /// <returns>The lines; empty while it is closed.</returns>
        public string StepBytes(int index) => _stepViews[index].BytesText;

        /// <summary>
        /// Reads what is to be shown. Called under the lock of the machine.
        /// </summary>
        /// <param name="trace">The bus.</param>
        /// <param name="rows">Its transfers.</param>
        /// <param name="line">The chosen line of the story; null for nothing.</param>
        /// <param name="id">The one transfer to show; 0 for the whole line.</param>
        /// <param name="clockHz">The clock of the times.</param>
        public void Read(IBusTraceSource? trace, IReadOnlyList<BusTransferRow> rows, BusStoryLine? line, int id, double clockHz)
        {
            _groupLine = line != null && line.Count > 1 ? line : null;
            BusTransferRow? row = null;
            int wanted = id != 0 ? id : _groupLine == null ? line?.First?.Id ?? 0 : 0;
            for (int i = rows.Count - 1; wanted != 0 && row == null && i >= 0; i--)
            {
                if (rows[i].Id == wanted) row = rows[i];
            }
            if (row == null)
            {
                _row = null;
                ReadGroup(rows);
                return;
            }
            bool same = _row != null && _row.Id == row.Id;
            if (ReferenceEquals(row, _row) && !_readAgain) return;
            if (!same)
            {
                _wantedChange = 0;
                _steps.Children.Clear();
                _stepViews.Clear();
                _stepsScroll.Offset = default;
            }
            bool samePart = same && _wantedChange == _firstChange;
            _firstChange = _wantedChange;
            _readAgain = false;
            _row = row;
            _hasLines = trace is IBusLineSource;
            if (!_hasLines && _part == BusDetailPart.Lines) _part = BusDetailPart.Steps;
            BusTransfer? transfer = Find(trace as IBusTransferSource, row.Id);
            ReadSteps(trace as IBusTransferSource, transfer, row, clockHz);
            if (_part == BusDetailPart.Bytes) ReadBytes(trace, transfer, row, clockHz);
            if (_part == BusDetailPart.Records) ReadRecords(trace!, row, clockHz);
            if (_part == BusDetailPart.Lines) ReadLines(trace!, transfer, row, clockHz, samePart);
        }

        /// <summary>Shows what was read.</summary>
        public void Draw()
        {
            bool one = _row != null;
            _back.IsVisible = one && _groupLine != null;
            _choiceRow.IsVisible = one;
            string cause = !one ? string.Empty : _row!.Cause.Length > 0 || !_row.IsFailed ? _row.Cause : _row.Result;
            _causeBox.IsVisible = cause.Length > 0;
            if (one)
            {
                BusTransferRow row = _row!;
                _title.Text = row.What;
                _cause.Text = cause;
                _facts.Text = "#" + Number(row.Id) + ", at " + row.Time + " s, " + Number(row.Bytes) + (row.Bytes == 1 ? " byte, " : " bytes, ")
                    + (row.IsFinished ? row.Took + ", " : string.Empty) + row.Result
                    + (row.Channel >= 0 ? ", channel " + Number(row.Channel) : string.Empty)
                    + (row.How.Length > 0 ? ", " + row.How : string.Empty);
            }
            else
            {
                _title.Text = _groupLine?.Text ?? string.Empty;
                _facts.Text = _groupLine == null ? string.Empty : "from " + _groupLine.Time + " s, " + _groupLine.Bytes + (_groupLine.Bytes.Length > 0 ? ", " : string.Empty) + _groupLine.Took + ". Choose one to see its steps.";
            }
            for (int i = 0; i < _choices.Length; i++) _choices[i].Classes.Set("chosen", (int)_part == i);
            _choices[(int)BusDetailPart.Lines].IsVisible = _hasLines;
            _stepsScroll.IsVisible = one && _part == BusDetailPart.Steps;
            _bytes.IsVisible = one && _part == BusDetailPart.Bytes;
            _recordsPart.IsVisible = one && _part == BusDetailPart.Records;
            _lines.IsVisible = one && _part == BusDetailPart.Lines;
            _group.IsVisible = !one && _groupLine != null;
        }

        private static ListBox PlainList(double size, bool mono)
        {
            ListBox list = new ListBox
            {
                Background = null,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                ItemTemplate = new FuncDataTemplate<string>((words, _) => UiParts.Text(words ?? string.Empty, size: size, mono: mono)),
            };
            Avalonia.Styling.Style tight = new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x));
            tight.Setters.Add(new Avalonia.Styling.Setter(PaddingProperty, new Thickness(6, mono ? 1 : 5)));
            tight.Setters.Add(new Avalonia.Styling.Setter(MinHeightProperty, 0.0));
            list.Styles.Add(tight);
            return list;
        }

        private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private static BusTransfer? Find(IBusTransferSource? source, int id)
        {
            if (source == null) return null;
            IReadOnlyList<BusTransfer> all = source.Transfers;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                if (all[i].Id == id) return all[i];
            }
            return null;
        }

        private void AskToRead()
        {
            _readAgain = true;
            ReadWanted?.Invoke();
        }

        private void OnGroupChosen(object? sender, SelectionChangedEventArgs e)
        {
            int at = _group.SelectedIndex;
            if (at >= 0 && e.AddedItems.Count > 0 && at < _groupIds.Count) TransferWanted?.Invoke(_groupIds[at]);
        }

        // The transfers a line stands for, the newest first as in the story.
        private void ReadGroup(IReadOnlyList<BusTransferRow> rows)
        {
            if (_groupLine == null) return;
            List<string> texts = new List<string>();
            List<int> ids = new List<int>();
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                if (!_groupLine.Holds(rows[i].Id) || rows[i].Member != _groupLine.First!.Member) continue;
                texts.Add(rows[i].Time + "   " + rows[i].What + "   " + (rows[i].IsFinished ? rows[i].Took : "going on"));
                ids.Add(rows[i].Id);
            }
            bool same = texts.Count == _groupTexts.Count;
            for (int i = 0; same && i < texts.Count; i++) same = texts[i] == _groupTexts[i];
            if (same && _group.ItemsSource != null)
            {
                if (_group.SelectedIndex >= 0) _group.SelectedIndex = -1;
                return;
            }
            _groupTexts.Clear();
            _groupTexts.AddRange(texts);
            _groupIds.Clear();
            _groupIds.AddRange(ids);
            _group.ItemsSource = texts;
        }

        // A step that is there stays, so an opened one stays open while the transfer goes on.
        private void ReadSteps(IBusTransferSource? source, BusTransfer? transfer, BusTransferRow row, double clockHz)
        {
            int count = Math.Min(MostSteps, row.Steps.Count);
            _moreSteps.IsVisible = row.Steps.Count > MostSteps;
            _moreSteps.Text = "The first " + Number(MostSteps) + " of " + Number(row.Steps.Count) + " steps; the file of Save holds them all.";
            for (int i = 0; i < count; i++)
            {
                if (i == _stepViews.Count)
                {
                    StepView view = new StepView();
                    int index = i;
                    view.OpenAsked += () => OpenStep(index);
                    _stepViews.Add(view);
                    _steps.Children.Add(view);
                }
                List<string> bytes = new List<string>();
                if (_stepViews[i].IsOpen && source != null && transfer != null) BusTransferBytes.ReadStep(source, transfer, i, bytes);
                _stepViews[i].Show(row, row.Steps[i], bytes, "+" + BusTraceWriter.Length(row.Steps[i].Start > row.Start ? row.Steps[i].Start - row.Start : 0, clockHz), _colours.KeyOf(row.Steps[i].Member));
            }
        }

        private void ReadBytes(IBusTraceSource? trace, BusTransfer? transfer, BusTransferRow row, double clockHz)
        {
            List<string> lines = new List<string>();
            _bytes.HasCommands = _hasLines;
            bool commands = _hasLines && _bytes.ShowCommands;
            if (transfer != null && commands) BusTransferBytes.ReadCommands(trace!, (IBusLineSource)trace!, transfer, clockHz, lines);
            else if (transfer != null) BusTransferBytes.ReadData((IBusTransferSource)trace!, transfer, lines);
            if (lines.Count == 0)
            {
                lines.Add(commands ? "no command bytes" : row.Bytes == 0 ? "no data bytes" : "These bytes are no longer kept: newer ones took their place.");
            }
            _bytes.Show("Bytes of transfer " + row.Id.ToString(CultureInfo.InvariantCulture), lines);
        }

        private void ReadRecords(IBusTraceSource trace, BusTransferRow row, double clockHz)
        {
            List<string> texts = new List<string>();
            int left = 0;
            AddRecords(trace, trace.Recorder, row, clockHz, texts, ref left);
            if (trace.LineRecorder != null) AddRecords(trace, trace.LineRecorder, row, clockHz, texts, ref left);
            // The two stores are each in order; a number of one width in front puts them together.
            if (trace.LineRecorder != null) texts.Sort(string.CompareOrdinal);
            _recordsNote.Text = texts.Count == 0 ? "No record of this transfer is kept any more."
                : left > 0 ? "The first " + Number(texts.Count) + "; " + Number(left) + " more go into the file of Save."
                : "Everything on the bus from its first record to its last, time from its start.";
            _records.ItemsSource = texts;
        }

        private static void AddRecords(IBusTraceSource trace, BusTraceRecorder store, BusTransferRow row, double clockHz, List<string> into, ref int left)
        {
            int width = row.LastRecord.ToString(CultureInfo.InvariantCulture).Length;
            int taken = 0;
            for (int i = store.FirstAtOrAfter(row.FirstRecord); i < store.Count; i++)
            {
                BusTraceRecord record = store.Get(i);
                if (record.Number > row.LastRecord) break;
                if (taken++ >= MostRecords)
                {
                    left++;
                    continue;
                }
                into.Add("#" + record.Number.ToString(CultureInfo.InvariantCulture).PadLeft(width) + "  +"
                    + BusTraceWriter.Length(record.Time > row.Start ? record.Time - row.Start : 0, clockHz).PadRight(9) + " "
                    + (record.IsMarker ? "mark: " + store.MarkerText(in record) : trace.DescribeRecord(in record)));
            }
        }

        private void ReadLines(IBusTraceSource trace, BusTransfer? transfer, BusTransferRow row, double clockHz, bool samePart)
        {
            if (transfer == null)
            {
                _lines.Show(null, 0, false, "This transfer is no longer kept.");
                return;
            }
            BusLinePicture picture = BusLinePicture.Read(trace, (IBusLineSource)trace, transfer, _firstChange);
            // Without one change kept nobody knows how the lines stood: they are not drawn as if they were quiet.
            bool allGone = picture.ChangesInAll == 0 && picture.StartIsLost;
            bool nothing = allGone || (picture.ChangesInAll == 0 && picture.Bytes.Count == 0);
            string note = allGone ? "The line changes of this transfer are gone: the store was full and the oldest were dropped."
                : nothing
                ? "No line change of this transfer is kept. It went this way: " + (row.How.Length > 0 ? row.How : "not known") + "."
                : picture.StartIsLost ? "The start is gone: the store was full and the oldest line changes were dropped." : string.Empty;
            _lines.Show(nothing ? null : picture, clockHz, samePart, note);
        }

        /// <summary>One step, with its bytes under it when it is open.</summary>
        private sealed class StepView : StackPanel
        {
            private readonly Button _open;
            private readonly TextBlock _time;
            private readonly Run _who = new Run { FontWeight = FontWeight.SemiBold };
            private readonly Run _text = new Run();
            private readonly TextBlock _took;
            private readonly Border _box;
            private readonly TextBlock _hex;
            private bool _isOpen;
            private string _colour = string.Empty;

            public StepView()
            {
                _open = UiParts.IconOnlyButton(LineIcons.ChevronRight, "Show the bytes of this step");
                _open.VerticalAlignment = VerticalAlignment.Top;
                _open.Click += (_, _) => OpenAsked?.Invoke();
                _time = UiParts.Text(string.Empty, "SecondaryTextBrush", 11, true);
                _time.Width = 72;
                _time.TextAlignment = TextAlignment.Right;
                _time.VerticalAlignment = VerticalAlignment.Top;
                _time.Margin = new Thickness(0, 6, 0, 0);
                TextBlock words = UiParts.Text(string.Empty);
                words.TextWrapping = TextWrapping.Wrap;
                words.TextTrimming = TextTrimming.None;
                words.Inlines!.Add(_who);
                words.Inlines!.Add(_text);
                _took = UiParts.Text(string.Empty, "SecondaryTextBrush", 11);
                Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("28,Auto,*,Auto"), ColumnSpacing = 8, MinHeight = 28 };
                Control[] parts = { _open, _time, words, _took };
                for (int i = 0; i < parts.Length; i++)
                {
                    Grid.SetColumn(parts[i], i);
                    row.Children.Add(parts[i]);
                }
                _hex = UiParts.Text(string.Empty, size: 11, mono: true);
                _hex.TextTrimming = TextTrimming.None;
                _box = new Border { Child = new ScrollViewer { Content = _hex, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto }, MaxHeight = 180, Padding = new Thickness(8), Margin = new Thickness(36, 0, 0, 4), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), IsVisible = false };
                UiParts.Themed(_box, Border.BackgroundProperty, "SectionBackgroundBrush");
                UiParts.Themed(_box, Border.BorderBrushProperty, "BorderBrush");
                Children.Add(row);
                Children.Add(_box);
            }

            public delegate void OpenWanted();

            public event OpenWanted? OpenAsked;

            public string Words { get; private set; } = string.Empty;

            public string BytesText => _box.IsVisible ? _hex.Text ?? string.Empty : string.Empty;

            public bool IsOpen
            {
                get => _isOpen;
                set
                {
                    _isOpen = value;
                    _open.Content = UiParts.Icon(value ? LineIcons.ChevronDown : LineIcons.ChevronRight);
                }
            }

            public void Show(BusTransferRow row, BusTransferStepRow step, List<string> bytes, string time, string colour)
            {
                _open.IsVisible = step.HasBytes;
                _time.Text = time;
                _who.Text = step.Who;
                if (_colour != colour)
                {
                    _colour = colour;
                    UiParts.Themed(_who, TextElement.ForegroundProperty, colour);
                }
                _text.Text = (step.Who.Length > 0 ? " " : string.Empty) + step.Text + (step.Bytes.Length > 0 && !step.Text.Contains(step.Bytes, StringComparison.Ordinal) ? ", " + step.Bytes : string.Empty);
                _took.Text = step.Took;
                _hex.Text = bytes.Count == 0 ? "These bytes are no longer kept: newer ones took their place." : string.Join('\n', bytes);
                _box.IsVisible = _isOpen && step.HasBytes;
                Words = time + "  " + step.Who + _text.Text + (step.Took.Length > 0 ? "  " + step.Took : string.Empty);
            }
        }
    }
}
