//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The lists of a page of the Bus Activity window: the story, what the computer asked and what came of it,
    /// a line for each piece of work; or every record. Beside it stand the details of the chosen line.
    /// </summary>
    public sealed class BusStoryArea : UserControl
    {
        /// <summary>How many of the newest records are shown; the file of Save holds them all.</summary>
        public const int MostRecords = 500;

        // Totals for each kind go over so many of the newest records.
        private const int MostCounted = 65536;

        // Narrower than this the details take the place of the list.
        private const double TwoPartsWidth = 820;

        private static readonly string[] BusKeys = { "SectionHeader1Brush", "SectionHeader2Brush", "SectionHeader3Brush", "SectionHeader4Brush", "AccentBrush", "SuccessBrush" };

        private readonly bool _all;
        private readonly Button _storyChoice;
        private readonly Button _recordsChoice;
        private readonly TextBox _find;
        private readonly ComboBox _device;
        private readonly ComboBox _channel;
        private readonly Button _problems;
        private readonly TextBlock _problemsWords;
        private readonly CheckBox _follow;
        private readonly BusFilterBar _filterBar;
        private readonly BusFilterBar _storyFilterBar;
        private readonly Button _storyFilterChoice;
        private bool _storyFilterOpen;
        private MenuFlyout? _lineMenu;
        private readonly bool _recordsOnly;
        private string _storyError = string.Empty;
        private readonly WrapPanel _kinds;
        private readonly TextBlock _totals;
        private readonly BusLineList _story;
        private readonly BusLineList _records;
        private readonly Border _listCard;
        private readonly Border _detailCard;
        private readonly GridSplitter _splitter;
        private readonly Grid _body;
        private readonly List<BusListLine> _storyLines = new List<BusListLine>();
        private readonly List<BusListLine> _recordLines = new List<BusListLine>();
        private readonly List<BusStoryLine> _told = new List<BusStoryLine>();
        private readonly List<BusTransferRow> _toldRows = new List<BusTransferRow>();
        private readonly List<int> _deviceChoices = new List<int>();
        private readonly List<string> _busOrder = new List<string>();
        private IReadOnlyList<BusReading> _readings = Array.Empty<BusReading>();
        private BusTransferFilter _filter = BusTransferFilter.None;
        private BusActivityKind _kindsThere;
        private BusActivityKind _kindsDrawn;
        private int _kindMask = -1;

        // The filter of the records, made ready for the bus it was last used on.
        private BusRecordFilter? _shown;
        private string _shownText = string.Empty;
        private IBusTraceSource? _shownTrace;
        private string _shownError = string.Empty;
        private bool _showRecords;
        private bool _anew;
        private bool _syncing;
        private int _toldMarks;
        private bool _tellAgain = true;
        private string _whyEmpty = string.Empty;
        private string _totalsWords = string.Empty;
        private int _problemCount;

        // What the user chose: a transfer of a bus, alone or as the line it stands in.
        private string _chosenBus = string.Empty;
        private int _chosen;
        private int _single;
        private bool _reveal;

        // 0 for the list alone, 1 for both, 2 for the details alone.
        private int _parts = -1;

        /// <summary>Something else is to be shown, so the page must read and draw again.</summary>
        public delegate void Changed();

        /// <summary>Raised when the user changed what is to be shown.</summary>
        public event Changed? ReadWanted;

        /// <summary>
        /// Raised when the user wants the bus to record only what the filter of the records shows.
        /// </summary>
        public event BusFilterBar.FilterChanged? RecordOnlyWanted;

        /// <summary>Makes the lists.</summary>
        /// <param name="all">Whether it is for all buses together.</param>
        /// <param name="colours">The colours of the devices, for the drawing of the lines.</param>
        public BusStoryArea(bool all, BusMemberColours colours)
            : this(all, colours, false)
        {
        }

        /// <summary>Makes the lists, or only the list of records for a bus that tells no transfers (the memory).</summary>
        /// <param name="all">Whether it is for all buses together.</param>
        /// <param name="colours">The colours of the devices, for the drawing of the lines.</param>
        /// <param name="recordsOnly">True to leave the story out: the records are always shown.</param>
        public BusStoryArea(bool all, BusMemberColours colours, bool recordsOnly)
        {
            _all = all;
            _recordsOnly = recordsOnly;
            _showRecords = recordsOnly;
            _storyChoice = Choice("Story", "What the computer asked and what came of it, a line for each piece of work");
            _storyChoice.Click += (_, _) => ShowRecords = false;
            _recordsChoice = Choice("Records", all ? "Every record of every bus and of the processor, in order" : "Every record, in order");
            _recordsChoice.Click += (_, _) => ShowRecords = true;
            _find = new TextBox { PlaceholderText = "Find, e.g. block 2,048", Width = 168, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(_find, "Find in the story");
            ToolTip.SetTip(_find, "Show only the lines with these words (Ctrl+F)");
            _find.TextChanged += (_, _) => AskAnew();
            _device = new ComboBox { MinWidth = 120, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(_device, "Device");
            _device.SelectionChanged += OnFilterChosen;
            _channel = new ComboBox { MinWidth = 120, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
            AutomationProperties.SetName(_channel, "Channel");
            _channel.Items.Add("all channels");
            for (int i = 0; i < 16; i++) _channel.Items.Add("channel " + i.ToString(CultureInfo.InvariantCulture));
            _channel.SelectedIndex = 0;
            _channel.SelectionChanged += OnFilterChosen;
            _problemsWords = UiParts.Text("Problems 0");
            StackPanel problemsContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            problemsContent.Children.Add(UiParts.Icon(LineIcons.WarningSign));
            problemsContent.Children.Add(_problemsWords);
            _problems = new Button { Content = problemsContent };
            _problems.Classes.Add("list-choice");
            ToolTip.SetTip(_problems, "Show only what went wrong. F8 goes to the next one.");
            _problems.Click += (_, _) => Filter = new BusTransferFilter(_filter.Device, _filter.Channel, !_filter.ErrorsOnly);
            _follow = new CheckBox { Content = "follow the newest", VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(_follow, "Show the details of each new transfer as it comes. Choosing one in the list switches this off.");
            _follow.IsCheckedChanged += (_, _) => Ask();
            // The filter row of the story costs a line of the list, so it is there only when asked for or in use:
            // at the window's smallest size the story needs the room.
            _storyFilterChoice = Choice("Filter", "Show only, or hide, transfers by device, result, bytes, block or words");
            _storyFilterChoice.Click += (_, _) => IsStoryFilterOpen = !IsStoryFilterOpen;

            WrapPanel bar = new WrapPanel { ItemSpacing = 8, LineSpacing = 4 };
            StackPanel views = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            views.Children.Add(_storyChoice);
            views.Children.Add(_recordsChoice);
            views.IsVisible = !recordsOnly;
            bar.Children.Add(views);
            bar.Children.Add(_find);
            if (!all)
            {
                bar.Children.Add(_device);
                bar.Children.Add(_channel);
            }
            bar.Children.Add(_problems);
            bar.Children.Add(_storyFilterChoice);
            bar.Children.Add(_follow);

            _kinds = new WrapPanel { ItemSpacing = 12, LineSpacing = 2 };
            _totals = UiParts.Text(string.Empty, "SecondaryTextBrush", 11);
            _totals.TextWrapping = TextWrapping.Wrap;
            _totals.TextTrimming = TextTrimming.None;
            _filterBar = new BusFilterBar(!all, "records", "kind:bytes -dir:out");
            // The transfers are told in the same words on every bus, so this row is the same on every page.
            _storyFilterBar = new BusFilterBar(false, "transfers", "device:8 -result:ok");
            _storyFilterBar.SetBus(BusTransferShown.Fields, BusTransferShown.SavedKind);
            _storyFilterBar.Changed += _ => AskAnew();
            _filterBar.Changed += _ => AskAnew();
            _filterBar.RecordOnlyWanted += text => RecordOnlyWanted?.Invoke(text);
            StackPanel recordsHead = new StackPanel { Spacing = 4 };
            recordsHead.Children.Add(_filterBar);
            recordsHead.Children.Add(_kinds);
            recordsHead.Children.Add(_totals);

            _story = new BusLineList("Story", false);
            _story.Chosen += OnChosen;
            _story.MenuWanted += OnStoryMenuWanted;
            Grid storyPart = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
            Grid.SetRow(_story, 1);
            storyPart.Children.Add(_storyFilterBar);
            storyPart.Children.Add(_story);
            StoryPart = storyPart;
            _records = new BusLineList("Records", true);
            _records.MenuWanted += OnRecordMenuWanted;
            Grid recordsPart = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
            Grid.SetRow(_records, 1);
            recordsPart.Children.Add(recordsHead);
            recordsPart.Children.Add(_records);
            RecordsPart = recordsPart;

            Grid listGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8 };
            Grid.SetRow(storyPart, 1);
            Grid.SetRow(recordsPart, 1);
            listGrid.Children.Add(bar);
            listGrid.Children.Add(storyPart);
            listGrid.Children.Add(recordsPart);
            _listCard = UiParts.Panel(listGrid);
            _listCard.Padding = new Thickness(8);

            Detail = new BusDetailPanel(colours);
            Detail.CloseWanted += CloseDetail;
            Detail.ReadWanted += Ask;
            Detail.TransferWanted += id => { _single = id; Ask(); };
            _detailCard = UiParts.Panel(Detail);
            _detailCard.Padding = new Thickness(12, 8);
            _splitter = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
            _body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,0,0") };
            Grid.SetColumn(_splitter, 1);
            Grid.SetColumn(_detailCard, 2);
            _body.Children.Add(_listCard);
            _body.Children.Add(_splitter);
            _body.Children.Add(_detailCard);
            Content = _body;
            SizeChanged += (_, _) => Arrange();
            Arrange();
        }

        /// <summary>Gets the story.</summary>
        public BusLineList Story => _story;

        /// <summary>Gets the records.</summary>
        public BusLineList Records => _records;

        /// <summary>Gets the details.</summary>
        public BusDetailPanel Detail { get; }

        /// <summary>Gets whether the details are open.</summary>
        public bool IsDetailOpen => _detailCard.IsVisible;

        /// <summary>Gets the chosen transfer; 0 for none.</summary>
        public int Chosen => _chosen;

        /// <summary>Gets the totals of each kind of record.</summary>
        public string TotalsText => _totalsWords;

        /// <summary>Gets or sets whether the records are listed rather than the story.</summary>
        public bool ShowRecords
        {
            get => _showRecords;
            set
            {
                // A bus that tells no transfers has no story to go to.
                _showRecords = value || _recordsOnly;
                AskAnew();
            }
        }

        /// <summary>Gets or sets which transfers the story shows.</summary>
        public BusTransferFilter Filter
        {
            get => _filter;
            set
            {
                _filter = value;
                AskAnew();
            }
        }

        /// <summary>Gets or sets the words a line must hold to be shown; empty for every line.</summary>
        public string Find
        {
            get => (_find.Text ?? string.Empty).Trim();
            set
            {
                _find.Text = value;
                AskAnew();
            }
        }

        /// <summary>
        /// Gets the filter row of the records: what is shown and what is hidden, in the filter words of the bus.
        /// </summary>
        public BusFilterBar RecordsFilter => _filterBar;

        /// <summary>
        /// Gets the filter row of the story: which transfers are shown and which are hidden, in words that are
        /// the same for every bus (<see cref="BusTransferShown"/>).
        /// </summary>
        public BusFilterBar StoryFilter => _storyFilterBar;

        /// <summary>
        /// Gets or sets whether the filter row of the story is shown. It always is while a filter is in use or was
        /// refused, so what narrows the list is never out of sight.
        /// </summary>
        public bool IsStoryFilterOpen
        {
            get => _storyFilterOpen || _storyFilterBar.Text.Length > 0 || _storyError.Length > 0;
            set
            {
                _storyFilterOpen = value;
                if (!value) _storyFilterBar.Text = string.Empty;
                Ask();
            }
        }

        /// <summary>Gets whether there is no story, only records: the page of a bus that tells no transfers.</summary>
        public bool IsRecordsOnly => _recordsOnly;

        /// <summary>
        /// Gives the terms a right-click on a line of the story offers as "Show only" and, with a minus sign, as "Hide".
        /// </summary>
        /// <param name="index">The line in the story, 0 for the first shown.</param>
        /// <returns>One <c>word:value</c> for each thing its first transfer holds; none for a mark.</returns>
        public IReadOnlyList<string> TermsOfStoryLine(int index)
        {
            List<string> terms = new List<string>();
            BusStoryLine? story = _story.LineAt(index).Story;
            if (story?.First != null) BusTransferShown.TermsOf(story.First, terms);
            return terms;
        }

        /// <summary>Opens the menu of a record, as a right-click on it does.</summary>
        /// <param name="index">The line in the list of records, 0 for the first shown.</param>
        public void OpenRecordMenu(int index)
        {
            List<string> terms = new List<string>();
            TermsOf(_records.LineAt(index), terms);
            ShowTermsMenu(terms, _filterBar, _records, false);
        }

        /// <summary>Closes the menu of a line that is open, if one is.</summary>
        public void CloseLineMenu()
        {
            _lineMenu?.Hide();
            _lineMenu = null;
        }

        /// <summary>Opens the menu of a line of the story, as a right-click on it does.</summary>
        /// <param name="index">The line in the story, 0 for the first shown.</param>
        public void OpenStoryMenu(int index)
        {
            List<string> terms = new List<string>();
            BusStoryLine? story = _story.LineAt(index).Story;
            if (story?.First != null) BusTransferShown.TermsOf(story.First, terms);
            ShowTermsMenu(terms, _storyFilterBar, _story, false);
        }

        /// <summary>
        /// Gives the terms a right-click on a record offers as "Show only" and, with a minus sign, as "Hide".
        /// </summary>
        /// <param name="index">The line in the list of records, 0 for the first shown.</param>
        /// <returns>One <c>word:value</c> for each thing the record holds; none for a mark.</returns>
        public IReadOnlyList<string> TermsOfRecord(int index)
        {
            List<string> terms = new List<string>();
            TermsOf(_records.LineAt(index), terms);
            return terms;
        }

        /// <summary>Gets or sets whether the details go along with the newest transfer.</summary>
        public bool FollowsNewest
        {
            get => _follow.IsChecked == true;
            set => _follow.IsChecked = value;
        }

        private Grid RecordsPart { get; }

        private Grid StoryPart { get; }

        /// <summary>Puts the cursor in the field of Find.</summary>
        public void FocusFind() => _find.Focus();

        /// <summary>Shows or hides a kind of record.</summary>
        /// <param name="kind">The kind.</param>
        /// <param name="on">Whether it is shown.</param>
        public void ShowKind(BusActivityKind kind, bool on)
        {
            _kindMask = on ? _kindMask | (int)kind : _kindMask & ~(int)kind;
            AskAnew();
        }

        /// <summary>Opens the details of a transfer and brings its line into sight.</summary>
        /// <param name="busId">Its bus.</param>
        /// <param name="id">Its number; 0 to follow the newest.</param>
        public void Choose(string busId, int id)
        {
            // A bus that tells no transfers has none to choose.
            if (_recordsOnly) return;
            _showRecords = false;
            _single = id;
            _chosen = id;
            _chosenBus = busId;
            _reveal = true;
            _syncing = true;
            _follow.IsChecked = id == 0;
            _syncing = false;
            Ask();
        }

        /// <summary>Goes to the next thing that went wrong after the chosen one, or to the first.</summary>
        /// <returns>False when nothing went wrong.</returns>
        public bool NextProblem()
        {
            int from = -1;
            for (int i = 0; i < _storyLines.Count; i++)
            {
                if (IsChosen(_storyLines[i])) from = i;
            }
            for (int step = 1; step <= _storyLines.Count; step++)
            {
                BusListLine line = _storyLines[(from + step) % _storyLines.Count];
                if (line.Kind != BusListLineKind.Problem) continue;
                Choose(line.Story!.BusId, line.Id);
                return true;
            }
            return false;
        }

        /// <summary>Closes the details.</summary>
        public void CloseDetail()
        {
            _chosen = 0;
            _single = 0;
            _chosenBus = string.Empty;
            _syncing = true;
            _follow.IsChecked = false;
            _syncing = false;
            _story.Mark(-1, false);
            Ask();
        }

        /// <summary>Reads what is to be shown. Called under the lock of the machine.</summary>
        /// <param name="readings">The buses, already read.</param>
        /// <param name="cpu">The processor, whose trace goes among the records of all buses; null to leave it out.</param>
        /// <param name="frozen">True to leave the lists as they are and read only the details.</param>
        /// <param name="whyEmpty">What to say when there is nothing.</param>
        public void Read(IReadOnlyList<BusReading> readings, CpuBase? cpu, bool frozen, string whyEmpty)
        {
            _readings = readings;
            if (!frozen || _anew)
            {
                _whyEmpty = whyEmpty;
                _problemCount = 0;
                int rows = 0;
                for (int i = 0; i < readings.Count; i++)
                {
                    _problemCount += readings[i].Problems;
                    rows += readings[i].Rows.Count;
                }
                if (rows > 0) _whyEmpty = "None of the " + Number(rows) + (rows == 1 ? " transfer fits" : " transfers fits") + " what is chosen above.";
                if (MustTell(readings)) Tell(readings);
                if (_showRecords) ReadRecords(readings, cpu);
            }
            ReadDetail(readings);
        }

        /// <summary>Shows what was read.</summary>
        public void Draw()
        {
            _storyChoice.Classes.Set("chosen", !_showRecords);
            _recordsChoice.Classes.Set("chosen", _showRecords);
            StoryPart.IsVisible = !_showRecords;
            RecordsPart.IsVisible = _showRecords;
            _find.IsVisible = !_showRecords;
            _device.IsVisible = !_showRecords;
            _problems.IsVisible = !_showRecords;
            _follow.IsVisible = !_showRecords;
            _storyFilterChoice.IsVisible = !_showRecords;
            _storyFilterBar.IsVisible = IsStoryFilterOpen;
            _storyFilterChoice.Classes.Set("chosen", IsStoryFilterOpen);
            _problems.Classes.Set("chosen", _filter.ErrorsOnly);
            _problemsWords.Text = "Problems " + Number(_problemCount);
            AutomationProperties.SetName(_problems, _problemsWords.Text);
            if (_showRecords)
            {
                DrawKinds();
                BusReading? own = !_all && _readings.Count > 0 ? _readings[0] : null;
                _filterBar.SetBus(own?.Trace as IBusFilterFields, own != null ? BusFilterStore.KindName(own.Entry.Kind) : string.Empty);
                _filterBar.ShowError(_shownError);
                _totals.Text = _totalsWords;
                _records.Show(_recordLines, _whyEmpty, _anew);
            }
            else
            {
                FillFilter();
                _storyFilterBar.ShowError(_storyError);
                _story.Show(_storyLines, _whyEmpty, _anew);
                MarkChosen();
            }
            _anew = false;
            Detail.Draw();
            Arrange();
        }

        private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private static Button Choice(string words, string tip)
        {
            Button button = new Button { Content = words, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            button.Classes.Add("list-choice");
            ToolTip.SetTip(button, tip);
            return button;
        }

        private void Ask()
        {
            if (!_syncing) ReadWanted?.Invoke();
        }

        private void AskAnew()
        {
            if (_syncing) return;
            _anew = true;
            _tellAgain = true;
            ReadWanted?.Invoke();
        }

        // The details stand beside the list, or in its place in a narrow window.
        private void Arrange()
        {
            bool open = !_showRecords && (Detail.TransferId != 0 || Detail.GroupTexts.Count > 0);
            bool both = Bounds.Width >= TwoPartsWidth;
            int parts = !open ? 0 : both ? 1 : 2;
            if (parts == _parts) return;
            _parts = parts;
            _detailCard.IsVisible = open;
            _listCard.IsVisible = !open || both;
            _splitter.IsVisible = open && both;
            _body.ColumnDefinitions[0].Width = new GridLength(open && !both ? 0 : 1, open && !both ? GridUnitType.Pixel : GridUnitType.Star);
            _body.ColumnDefinitions[1].Width = new GridLength(open && both ? 8 : 0);
            _body.ColumnDefinitions[2].Width = new GridLength(open ? 1 : 0, open ? GridUnitType.Star : GridUnitType.Pixel);
        }

        // The words are made again only when a transfer came or changed: most of the time nothing did.
        private bool MustTell(IReadOnlyList<BusReading> readings)
        {
            int at = 0;
            int marks = 0;
            bool same = !_tellAgain;
            for (int r = 0; r < readings.Count; r++)
            {
                marks += readings[r].Marks.Count;
                IReadOnlyList<BusTransferRow> rows = readings[r].Rows;
                for (int i = 0; same && i < rows.Count; i++, at++) same = at < _toldRows.Count && ReferenceEquals(rows[i], _toldRows[at]);
            }
            same &= at == _toldRows.Count && marks == _toldMarks;
            if (same) return false;
            _tellAgain = false;
            _toldMarks = marks;
            _toldRows.Clear();
            for (int r = 0; r < readings.Count; r++) _toldRows.AddRange(readings[r].Rows);
            return true;
        }

        private void Tell(IReadOnlyList<BusReading> readings)
        {
            _storyLines.Clear();
            // A filter that is refused shows everything, and the row says why.
            BusTransferShown.TryMake(_storyFilterBar.Text, out BusTransferShown shown, out _storyError);
            for (int r = 0; r < readings.Count; r++)
            {
                BusReading reading = readings[r];
                _told.Clear();
                BusStoryLine.Tell(reading.Entry.Id, reading.Rows, reading.Marks, _filter, shown, Find, reading.ClockHz, _told);
                for (int i = 0; i < _told.Count; i++)
                {
                    // A mark stands in every recording that was on, and is shown once.
                    if (_told[i].IsMark && r > 0 && HasMark(_told[i].Record)) continue;
                    int member = _told[i].First?.Member ?? -1;
                    _storyLines.Add(BusListLine.Of(_told[i], BusDrawing.IconOf(reading.Entry.Kind, KindOf(reading, member)), reading.Colours.KeyOf(member), _all));
                }
            }
            if (readings.Count > 1) _storyLines.Sort(CompareLines);
        }

        private bool HasMark(long record)
        {
            for (int i = 0; i < _storyLines.Count; i++)
            {
                if (_storyLines[i].Kind == BusListLineKind.Mark && _storyLines[i].Record == record) return true;
            }
            return false;
        }

        private static int CompareLines(BusListLine a, BusListLine b) => a.CompareTo(b);

        private static BusMemberKind KindOf(BusReading reading, int member)
        {
            for (int i = 0; i < reading.Cards.Count; i++)
            {
                if (reading.Cards[i].Number == member) return reading.Cards[i].Kind;
            }
            return BusMemberKind.Other;
        }

        private void ReadRecords(IReadOnlyList<BusReading> readings, CpuBase? cpu)
        {
            List<BusTraceTimelineEntry> entries = new List<BusTraceTimelineEntry>();
            double clockHz = readings.Count > 0 ? readings[0].ClockHz : 0;
            if (_all)
            {
                DebugBusEntry[] buses = new DebugBusEntry[readings.Count];
                for (int i = 0; i < buses.Length; i++) buses[i] = readings[i].Entry;
                BusTraceTimeline merged = new BusTraceTimeline(buses, cpu);
                // A filter that is refused shows everything, and the row says why.
                merged.TrySetShown(_filterBar.Text, out _shownError);
                merged.ReadNewest(MostRecords, entries);
                int total = merged.Count(0);
                _totalsWords = total == 0 ? string.Empty : Number(total) + " records of every bus that records, and of the processor's trace"
                    + (total > entries.Count ? "; the newest " + Number(entries.Count) + " are here" : string.Empty);
            }
            else if (readings.Count > 0 && readings[0].Trace != null)
            {
                ReadOwnRecords(readings[0], entries);
            }
            _recordLines.Clear();
            for (int i = 0; i < entries.Count; i++)
            {
                BusTraceTimelineEntry entry = entries[i];
                _recordLines.Add(BusListLine.Of(in entry, entry.IsCpu ? "SecondaryTextBrush" : BusKey(entry.BusId), _all, clockHz));
            }
            if (_recordLines.Count == 0 && readings.Count > 0 && readings[0].Kept > 0)
            {
                _whyEmpty = _filterBar.Text.Length > 0 && _shownError.Length == 0
                    ? "None of the records kept fits the filter above. \"Show all\" takes it away."
                    : "None of the records kept is of a kind that is ticked.";
            }
        }

        // Each bus has its own colour, in the order they are first seen.
        private string BusKey(string busId)
        {
            int at = _busOrder.IndexOf(busId);
            if (at < 0)
            {
                at = _busOrder.Count;
                _busOrder.Add(busId);
            }
            return BusKeys[at % BusKeys.Length];
        }

        private void ReadOwnRecords(BusReading reading, List<BusTraceTimelineEntry> entries)
        {
            IBusTraceSource trace = reading.Trace!;
            ReadyFilter(trace);
            int[] totals = new int[BusActivityKinds.Count];
            long counted = 0;
            AddNewest(reading, trace.Recorder, entries, totals, ref counted);
            if (trace.LineRecorder != null)
            {
                AddNewest(reading, trace.LineRecorder, entries, totals, ref counted);
                entries.Sort(CompareEntries);
                // A mark is in both stores.
                for (int i = entries.Count - 1; i > 0; i--)
                {
                    if (entries[i].Number == entries[i - 1].Number) entries.RemoveAt(i);
                }
                if (entries.Count > MostRecords) entries.RemoveRange(0, entries.Count - MostRecords);
            }
            StringBuilder words = new StringBuilder(Number(reading.Kept)).Append(" kept");
            words.Append(reading.LostText);
            if (counted < reading.Kept) words.Append("; of the newest ").Append(Number(counted));
            for (int i = 0; i < totals.Length; i++)
            {
                if (totals[i] > 0) _kindsThere |= BusActivityKinds.All[i];
                if (totals[i] > 0) words.Append(", ").Append(Number(totals[i])).Append(' ').Append(BusActivityKinds.NameOf(BusActivityKinds.All[i]));
            }
            if (reading.Kept > MostRecords) words.Append(". The newest ").Append(Number(entries.Count)).Append(" are here.");
            _totalsWords = words.ToString();
        }

        private static int CompareEntries(BusTraceTimelineEntry a, BusTraceTimelineEntry b) => a.Number.CompareTo(b.Number);

        private void AddNewest(BusReading reading, BusTraceRecorder store, List<BusTraceTimelineEntry> entries, int[] totals, ref long counted)
        {
            int last = Math.Max(0, store.Count - MostCounted);
            int first = entries.Count;
            for (int i = store.Count - 1; i >= last; i--)
            {
                BusTraceRecord record = store.Get(i);
                counted++;
                int kind = record.IsMarker ? -1 : BusActivityKinds.IndexOf(record.Kind);
                if (kind >= 0) totals[kind]++;
                if (entries.Count - first >= MostRecords || (!record.IsMarker && ((int)record.Kind & _kindMask) == 0)) continue;
                if (_shown != null && !record.IsMarker && !_shown.Shows(in record)) continue;
                entries.Add(record.IsMarker
                    ? new BusTraceTimelineEntry(record.Number, record.Time, reading.Entry.Id, store.MarkerText(in record), reading.Entry.Id)
                    : new BusTraceTimelineEntry(reading.Entry.Id, reading.Trace!.DescribeRecord(in record), reading.Trace, in record));
            }
            entries.Reverse(first, entries.Count - first);
        }

        // Makes the filter of the row ready for this bus; done again only when the text or the bus changed.
        private void ReadyFilter(IBusTraceSource trace)
        {
            string text = _filterBar.Text;
            if (text == _shownText && ReferenceEquals(trace, _shownTrace)) return;
            _shownText = text;
            _shownTrace = trace;
            _shown = null;
            _shownError = string.Empty;
            if (text.Length == 0) return;
            if (!(trace is IBusFilterFields fields))
            {
                _shownError = "This bus has no filter words.";
                return;
            }
            // A filter that is refused shows everything, and the row says why.
            if (BusRecordFilter.TryCompile(text, fields, trace.DescribeRecord, out BusRecordFilter? made, out _shownError) && !made!.IsEmpty) _shown = made;
        }

        // "Show only" and "Hide" for each thing the record under the pointer holds.
        private void OnRecordMenuWanted(BusListLine line, Control at)
        {
            List<string> terms = new List<string>();
            TermsOf(line, terms);
            ShowTermsMenu(terms, _filterBar, at, true);
        }

        // At the pointer for a right-click; over the list when it is opened without one.
        private void ShowTermsMenu(List<string> terms, BusFilterBar bar, Control at, bool atPointer)
        {
            if (terms.Count == 0) return;
            CloseLineMenu();
            MenuFlyout menu = new MenuFlyout { Placement = atPointer ? PlacementMode.Pointer : PlacementMode.Center };
            _lineMenu = menu;
            for (int sign = 0; sign < 2; sign++)
            {
                if (sign == 1) menu.Items.Add(new Separator());
                for (int i = 0; i < terms.Count; i++)
                {
                    string term = (sign == 1 ? "-" : string.Empty) + terms[i];
                    MenuItem item = new MenuItem { Header = (sign == 1 ? "Hide  " : "Show only  ") + terms[i] };
                    item.Click += (_, _) => bar.Add(term);
                    menu.Items.Add(item);
                }
            }
            menu.ShowAt(at, atPointer);
        }

        // "Show only" and "Hide" for what the transfer under the pointer holds.
        private void OnStoryMenuWanted(BusListLine line, Control at)
        {
            List<string> terms = new List<string>();
            if (line.Story?.First != null) BusTransferShown.TermsOf(line.Story.First, terms);
            ShowTermsMenu(terms, _storyFilterBar, at, true);
        }

        private static void TermsOf(BusListLine line, List<string> terms)
        {
            if (line.Trace is IBusFilterFields fields)
            {
                BusTraceRecord record = line.RecordData;
                BusFilterEdit.TermsOf(fields, in record, terms);
            }
        }

        private void DrawKinds()
        {
            _kinds.IsVisible = !_all;
            if (_kindsThere == _kindsDrawn) return;
            _kindsDrawn = _kindsThere;
            _kinds.Children.Clear();
            for (int i = 0; i < BusActivityKinds.Count; i++)
            {
                BusActivityKind kind = BusActivityKinds.All[i];
                if ((_kindsThere & kind) == 0) continue;
                CheckBox box = new CheckBox { Content = BusActivityKinds.NameOf(kind), IsChecked = (_kindMask & (int)kind) != 0 };
                box.IsCheckedChanged += (_, _) => ShowKind(kind, box.IsChecked == true);
                _kinds.Children.Add(box);
            }
        }

        private void ReadDetail(IReadOnlyList<BusReading> readings)
        {
            if (FollowsNewest)
            {
                for (int i = _storyLines.Count - 1; i >= 0; i--)
                {
                    if (_storyLines[i].Kind == BusListLineKind.Mark) continue;
                    _chosen = _storyLines[i].Story!.Last!.Id;
                    _single = _chosen;
                    _chosenBus = _storyLines[i].Story!.BusId;
                    break;
                }
            }
            BusReading? reading = null;
            for (int i = 0; i < readings.Count; i++)
            {
                if (readings[i].Entry.Id == _chosenBus) reading = readings[i];
            }
            BusStoryLine? line = null;
            for (int i = 0; _chosen != 0 && line == null && i < _storyLines.Count; i++)
            {
                if (IsChosen(_storyLines[i])) line = _storyLines[i].Story;
            }
            Detail.Read(reading?.Trace, reading?.Rows ?? Array.Empty<BusTransferRow>(), line, _single != 0 ? _single : line == null ? _chosen : 0, reading?.ClockHz ?? 0);
        }

        private bool IsChosen(BusListLine line) => _chosen != 0 && line.Story != null && line.Story.Holds(_chosen) && line.Story.BusId == _chosenBus;

        private void MarkChosen()
        {
            int index = -1;
            for (int i = 0; _chosen != 0 && i < _story.Count; i++)
            {
                if (!IsChosen(_story.LineAt(i))) continue;
                index = i;
                break;
            }
            _story.Mark(index, _reveal);
            // The details that open beside it make the list lower, so it is brought into sight once more when all has its place.
            if (_reveal && index >= 0) Dispatcher.UIThread.Post(() => { if (index < _story.Count) _story.Mark(index, true); }, DispatcherPriority.Background);
            _reveal = false;
        }

        private void OnChosen(BusListLine line)
        {
            if (line.Story == null || line.Story.IsMark) return;
            if (IsChosen(line) && _single == 0 && !FollowsNewest) return;
            _chosen = line.Id;
            _single = 0;
            _chosenBus = line.Story.BusId;
            _syncing = true;
            _follow.IsChecked = false;
            _syncing = false;
            Ask();
        }

        private void OnFilterChosen(object? sender, SelectionChangedEventArgs e)
        {
            if (_syncing || _device.SelectedIndex < 0) return;
            Filter = new BusTransferFilter(_deviceChoices[_device.SelectedIndex], _channel.SelectedIndex - 1, _filter.ErrorsOnly);
        }

        // The devices to choose from: those on the bus, and those a program called for in vain.
        private void FillFilter()
        {
            if (_all || _readings.Count == 0) return;
            BusReading reading = _readings[0];
            _channel.IsVisible = reading.Entry.Kind == BusKind.Iec;
            List<int> devices = new List<int> { BusTransferFilter.Every };
            for (int i = 0; i < reading.Cards.Count; i++) AddOnce(devices, reading.Cards[i].Number);
            for (int i = 0; i < reading.Rows.Count; i++) AddOnce(devices, reading.Rows[i].Member);
            AddOnce(devices, _filter.Device);
            devices.Sort();
            bool same = devices.Count == _deviceChoices.Count;
            for (int i = 0; same && i < devices.Count; i++) same = devices[i] == _deviceChoices[i];
            _syncing = true;
            if (!same)
            {
                _deviceChoices.Clear();
                _deviceChoices.AddRange(devices);
                _device.Items.Clear();
                for (int i = 0; i < devices.Count; i++) _device.Items.Add(devices[i] < 0 ? "every device" : NameOf(reading, devices[i]));
            }
            int wanted = _deviceChoices.IndexOf(_filter.Device);
            if (_device.SelectedIndex != wanted) _device.SelectedIndex = wanted;
            if (_channel.SelectedIndex != _filter.Channel + 1) _channel.SelectedIndex = _filter.Channel + 1;
            _syncing = false;
        }

        private static string NameOf(BusReading reading, int member)
        {
            for (int i = 0; i < reading.Cards.Count; i++)
            {
                if (reading.Cards[i].Number == member) return reading.Cards[i].Title;
            }
            return reading.Source?.MemberName(member) ?? "device " + member.ToString(CultureInfo.InvariantCulture);
        }

        private static void AddOnce(List<int> devices, int device)
        {
            if (device >= 0 && !devices.Contains(device)) devices.Add(device);
        }
    }
}
