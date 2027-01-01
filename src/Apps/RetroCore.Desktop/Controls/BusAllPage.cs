//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using RetroCore.CPU.Base;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The page of all buses together: at the left the recorder of each bus, at the right one story of all of
    /// them in order, or every record with those of the processor's trace among them.
    /// </summary>
    public sealed class BusAllPage : UserControl, IBusPage
    {
        // In a narrower window the recorders are folded away until they are asked for.
        private const double TreeWidth = 900;

        private readonly BusActivityWindow _window;
        private readonly BusToolRow _tools;
        private readonly Button _treeButton;
        private readonly Grid _body;
        private readonly Border _treeCard;
        private readonly List<BusReading> _readings = new List<BusReading>();
        private bool _treeChosen;

        /// <summary>Makes the page.</summary>
        /// <param name="window">The window.</param>
        /// <param name="engine">The engine with the machine.</param>
        public BusAllPage(BusActivityWindow window, EmulationEngine engine)
        {
            _window = window;
            _tools = new BusToolRow(window, engine, string.Empty, BusKind.Memory);
            _treeButton = UiParts.IconButton(LineIcons.Hub, "Recorders", "Show or hide the recorder of each bus");
            _treeButton.Classes.Add("list-choice");
            _treeButton.Click += (_, _) => { _treeChosen = true; ShowTree(!_treeCard!.IsVisible); };
            Grid top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
            Grid.SetColumn(_tools, 1);
            top.Children.Add(_treeButton);
            top.Children.Add(_tools);

            Tree = new BusRecorderTree(engine, string.Empty);
            StackPanel treePanel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 0) };
            treePanel.Children.Add(UiParts.Text("Recorders", bold: true));
            treePanel.Children.Add(Tree);
            _treeCard = UiParts.Panel(new ScrollViewer { Content = treePanel });
            GridSplitter splitter = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
            Area = new BusStoryArea(true, new BusMemberColours());
            Area.ReadWanted += window.RefreshNow;
            _body = new Grid { ColumnDefinitions = new ColumnDefinitions("260,8,*") };
            Grid.SetColumn(splitter, 1);
            Grid.SetColumn(Area, 2);
            _body.Children.Add(_treeCard);
            _body.Children.Add(splitter);
            _body.Children.Add(Area);
            Grid root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8 };
            Grid.SetRow(_body, 1);
            root.Children.Add(top);
            root.Children.Add(_body);
            Content = root;
            SizeChanged += (_, _) => { if (!_treeChosen && Bounds.Width > 0) ShowTree(Bounds.Width >= TreeWidth); };
        }

        /// <summary>Gets the lists and the details.</summary>
        public BusStoryArea Area { get; }

        /// <summary>Gets the recorders.</summary>
        public BusRecorderTree Tree { get; }

        /// <inheritdoc/>
        public BusStoryArea? Lists => Area;

        /// <inheritdoc/>
        public BusToolRow Tools => _tools;

        /// <inheritdoc/>
        public void Read(MachineBase machine, IReadOnlyList<DebugBusEntry> buses, bool isRunning)
        {
            bool frozen = _window.IsFrozen;
            bool same = buses.Count == _readings.Count;
            for (int i = 0; same && i < buses.Count; i++) same = _readings[i].Entry.Id == buses[i].Id;
            if (!same)
            {
                _readings.Clear();
                for (int i = 0; i < buses.Count; i++) _readings.Add(new BusReading(buses[i]));
            }
            bool records = false;
            for (int i = 0; i < buses.Count; i++)
            {
                if (frozen) _readings[i].ReadCounts(buses[i]);
                else _readings[i].Read(machine, buses[i]);
                records |= _readings[i].IsTracing;
            }
            _tools.Read(machine, null);
            Tree.Read(machine);
            CpuBase cpu = machine.Cpu;
            Area.Read(_readings, cpu, frozen, records
                ? "Nothing has gone over a bus that records."
                : "Nothing is recorded. Tick a bus at the left, and what goes over it shows here. The processor's own trace is switched on with the command trace.on.");
        }

        /// <inheritdoc/>
        public void Draw()
        {
            _tools.Draw();
            Tree.Draw();
            Area.Draw();
        }

        /// <inheritdoc/>
        public string StatusText()
        {
            int on = 0;
            int transfers = 0;
            int problems = 0;
            for (int i = 0; i < _readings.Count; i++)
            {
                on += _readings[i].IsTracing ? 1 : 0;
                transfers += _readings[i].Rows.Count;
                problems += _readings[i].Problems;
            }
            return Number(on) + " of " + Number(_readings.Count) + (_readings.Count == 1 ? " bus records, " : " buses record, ")
                + Number(transfers) + (transfers == 1 ? " transfer, " : " transfers, ") + Number(problems) + (problems == 1 ? " problem" : " problems");
        }

        /// <inheritdoc/>
        public string KeptText()
        {
            long kept = 0;
            long lost = 0;
            for (int i = 0; i < _readings.Count; i++)
            {
                kept += _readings[i].Kept;
                lost += _readings[i].Lost;
            }
            return Number(kept) + " records kept" + (lost > 0 ? ", " + Number(lost) + " not kept" : string.Empty);
        }

        private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private void ShowTree(bool show)
        {
            _treeCard.IsVisible = show;
            _treeButton.Classes.Set("chosen", show);
            _body.ColumnDefinitions[0].Width = new GridLength(show ? 260 : 0);
            _body.ColumnDefinitions[1].Width = new GridLength(show ? 8 : 0);
        }
    }
}
