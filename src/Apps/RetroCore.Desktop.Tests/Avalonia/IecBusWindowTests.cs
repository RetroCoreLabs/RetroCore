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
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Iec;
using RetroCore.Buses.IEC;
using RetroCore.Buses.IEC.Tests;
using RetroCore.Desktop.Themes;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Tests.Avalonia
{
    using SystemBus = RetroCore.SystemBus.SystemBus;

    /// <summary>
    /// The window of the IEC bus against a bus with real traffic on it: a computer and a drive that
    /// talk line change by line change.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class IecBusWindowTests
    {
        private readonly List<string> _commands = new List<string>();
        private string _answer = "done";
        private bool _works = true;
        private IecMachine _machine = null!;
        private EmulationEngine _engine = null!;
        private IecTraffic _traffic = null!;
        private IBusTraceSource _trace = null!;
        private IecBusWindow _window = null!;

        /// <summary>A machine with an IEC bus that records, and the window on it.</summary>
        [SetUp]
        public void SetUp()
        {
            _commands.Clear();
            _answer = "done";
            _works = true;
            _machine = new IecMachine();
            _engine = new EmulationEngine();
            _engine.AttachMachine(_machine);
            _traffic = new IecTraffic(_machine.Iec, 8);
            _trace = _machine.DebugBuses.Buses[_machine.DebugBuses.Buses.Count - 1].Trace!;
        }

        /// <summary>Closes the window.</summary>
        [TearDown]
        public void TearDown()
        {
            _window?.Close();
            _engine.DetachMachine();
        }

        /// <summary>A LOAD is one row with its steps below it, its lines and its bytes.</summary>
        [AvaloniaTest]
        public void ALoad_ShowsItsStepsLinesAndBytes()
        {
            Open(true);
            _traffic.Load("GAME", new byte[] { 0x01, 0x08, 0x41, 0x42 });
            Refresh();

            Assert.That(_window.ShownTransfers, Has.Count.EqualTo(1));
            Assert.That(_window.ChosenTransfer, Is.EqualTo(1), "the newest is chosen");
            List<string> texts = VisibleTexts();
            Assert.That(texts, Does.Contain("LOAD \"GAME\" from drive 8"));
            Assert.That(texts, Does.Contain("sends 4 bytes"), "its steps are open: " + string.Join(" | ", texts));
            BusLinePicture picture = _window.LinesPanel.Picture!;
            Assert.That(picture.Spans, Is.Not.Empty);
            Assert.That(picture.Bytes[0].Name, Is.EqualTo("LISTEN 8"));
            Assert.That(picture.Spans[0].Line, Is.Zero.Or.EqualTo(1).Or.EqualTo(2));
            Assert.That(string.Join("|", _window.BytesPanel.Lines), Does.Contain("4 bytes from the device:").And.Contain("01 08 41 42"));

            _window.BytesPanel.ShowCommands = true;
            Assert.That(string.Join("|", _window.BytesPanel.Lines), Does.Contain("28  LISTEN 8").And.Contain("5F  UNTALK"));
        }

        /// <summary>
        /// The table starts at its top whichever transfer is open. Rows differ in height, and a list that
        /// guesses the height of rows out of sight left a hole above the first one.
        /// </summary>
        [AvaloniaTest]
        public void TheFirstTransfer_StaysAtTheTop()
        {
            Open(true);
            for (int i = 1; i <= 6; i++)
            {
                _traffic.Load("FILE" + i, new byte[] { 1 });
                Refresh();
            }
            for (int chosen = 6; chosen > 0; chosen--)
            {
                _window.Choose(chosen);
                Refresh();
                List<ListBox> lists = PartsOf<ListBox>(PartsOf<Controls.BusTransferList>()[0]);
                double scrolled = lists[0].Scroll!.Offset.Y;
                double top = global::Avalonia.VisualExtensions.TranslatePoint(lists[0].ContainerFromIndex(0)!, default, lists[0])!.Value.Y;
                Assert.That(top + scrolled, Is.EqualTo(0).Within(1), "transfer " + chosen + " chosen");
            }
        }

        /// <summary>A drive's card is red when its last transfer went wrong, and no longer once the next one begins.</summary>
        [AvaloniaTest]
        public void ACard_ShowsTheError_UntilTheNextTransfer()
        {
            Open(true);
            _traffic.Load("NONE", new byte[0]);
            Refresh();
            List<string> texts = VisibleTexts(PartsOf<Controls.IecDeviceCardsPanel>()[0]);
            Assert.That(texts, Does.Contain("Drive 8: Commodore 1541").And.Contain("idle"));
            Assert.That(texts, Does.Contain("nothing came: file not found"));

            _traffic.Command(0x28, 0xF0);
            Refresh();
            texts = VisibleTexts(PartsOf<Controls.IecDeviceCardsPanel>()[0]);
            Assert.That(texts, Has.Some.StartsWith("busy: "));
            Assert.That(texts, Does.Not.Contain("nothing came: file not found"));
        }

        /// <summary>A long list shows its newest first; older ones come when asked for, or when one is chosen by number.</summary>
        [AvaloniaTest]
        public void ALongList_BringsTheOlderOnes_WhenAskedFor()
        {
            Open(true);
            for (int i = 0; i < 450; i++)
            {
                _traffic.Load("F", new byte[] { 1 });
            }
            Refresh();
            Assert.That(_window.ShownTransfers, Has.Count.EqualTo(200));
            Assert.That(_window.ShownTransfers[199].Id, Is.EqualTo(450), "the newest");

            Click("Show older ones, 250 more");
            Assert.That(_window.ShownTransfers, Has.Count.EqualTo(400));

            _window.Choose(7);
            Refresh();
            Assert.That(_window.ShownTransfers[0].Id, Is.EqualTo(7));
            Assert.That(_window.ShownTransfers, Has.Count.EqualTo(444));
        }

        /// <summary>
        /// The newest is followed until the user chooses one; that one then stays, also while others
        /// come, and "newest" follows again.
        /// </summary>
        [AvaloniaTest]
        public void AChosenTransfer_StaysChosen()
        {
            Open(true);
            _traffic.Load("ONE", new byte[] { 1 });
            _traffic.Load("TWO", new byte[] { 2 });
            Refresh();
            Assert.That(_window.ChosenTransfer, Is.EqualTo(2));

            _window.Choose(1);
            _traffic.Load("THREE", new byte[] { 3 });
            Refresh();
            Assert.That(_window.ChosenTransfer, Is.EqualTo(1));
            Assert.That(string.Join("|", _window.BytesPanel.Lines), Does.Contain("01"));

            _window.Choose(0);
            Assert.That(_window.ChosenTransfer, Is.EqualTo(3));
            Assert.That(_window.StateText, Does.Contain("chosen: 3 (follows the newest)"));
        }

        /// <summary>The filter shows one device, or only what went wrong, and says when nothing fits.</summary>
        [AvaloniaTest]
        public void TheFilter_ShowsWhatIsAskedFor()
        {
            Open(true);
            _traffic.Load("ONE", new byte[] { 1 });
            _traffic.Load("NONE", new byte[0]);
            _machine.Iec.NoteShortcut(IecShortcut.Load, 9, "NINE", 14, string.Empty);
            Refresh();
            Assert.That(Ids(), Is.EqualTo(new[] { 1, 2, 3 }));

            _window.SetFilter(new BusTransferFilter(8, BusTransferFilter.Every, false));
            Assert.That(Ids(), Is.EqualTo(new[] { 1, 2 }));
            _window.SetFilter(new BusTransferFilter(BusTransferFilter.Every, BusTransferFilter.Every, true));
            Assert.That(Ids(), Is.EqualTo(new[] { 2 }));
            _window.SetFilter(new BusTransferFilter(9, 5, false));
            Assert.That(VisibleTexts(), Does.Contain("None of the 3 transfers fits what is chosen under Show."));
            _window.SetFilter(BusTransferFilter.None);
            Assert.That(Ids(), Is.EqualTo(new[] { 1, 2, 3 }));
        }

        /// <summary>A file that skipped the bus has no lines, and the window says why.</summary>
        [AvaloniaTest]
        public void AShortcut_SaysWhyThereAreNoLines()
        {
            Open(true);
            _machine.Iec.NoteShortcut(IecShortcut.Load, 8, "GAME", 6002, string.Empty);
            Refresh();

            Assert.That(_window.LinesPanel.Picture, Is.Null);
            Assert.That(_window.LinesPanel.Note, Does.StartWith("No line change of this transfer is kept. It went this way: shortcut"));
        }

        /// <summary>The buttons run the commands of the same meaning, and an error stands in the red strip.</summary>
        [AvaloniaTest]
        public void TheButtons_RunCommands_AndAnErrorStandsOut()
        {
            Open(false);
            Assert.That(VisibleTexts(), Does.Contain("Recording is off. Press Record, and what goes over the bus shows here."));
            Click("Record");
            Assert.That(_commands, Is.EqualTo(new[] { "bus.trace on iec" }));

            _trace.SetTracing(true);
            Refresh();
            _works = false;
            _answer = "bus.trace: it did not work.";
            Click("Recording");
            Assert.That(_commands[1], Is.EqualTo("bus.trace off iec"));
            Assert.That(_window.ErrorText, Is.EqualTo("bus.trace: it did not work."));
            Assert.That(_window.StateText, Does.Contain("ERROR: bus.trace: it did not work."));

            _works = true;
            Click("Clear");
            Assert.That(_commands, Has.Count.EqualTo(2), "it asks first");
            Dialogs.Open[0].Press("Clear");
            Dispatcher.UIThread.RunJobs();
            Assert.That(_commands[2], Is.EqualTo("bus.clear iec"));
            Assert.That(_window.ErrorText, Is.Empty, "the error is over");
        }

        /// <summary>A machine stopped by a bus event says so, and Go on lets it run.</summary>
        [AvaloniaTest]
        public void AStoppedMachine_SaysWhy()
        {
            Open(true);
            Assert.That(_machine.DebugBuses.Stops.TryAdd(_machine, _machine.DebugBuses.Buses[_machine.DebugBuses.Buses.Count - 1], "command:open", out _, out string error), Is.True, error);
            _traffic.Command(0x28, 0xF0);
            Refresh();

            Assert.That(_window.StoppedText, Does.StartWith("The machine stands still: Bus event on iec (command:open): "));
            Click("Go on");
            Assert.That(_commands, Is.EqualTo(new[] { "machine.run" }));
        }

        /// <summary>When another machine is started nothing of the one before stays.</summary>
        [AvaloniaTest]
        public void AnotherMachine_StartsEmpty()
        {
            Open(true);
            _traffic.Load("ONE", new byte[] { 1 });
            Refresh();
            _engine.DetachMachine();
            Refresh();

            Assert.That(_window.ShownTransfers, Is.Empty);
            Assert.That(_window.ChosenTransfer, Is.Zero);
            Assert.That(_window.LinesPanel.Picture, Is.Null);
            Assert.That(VisibleTexts(), Does.Contain("No machine with a serial bus is running."));
        }

        /// <summary>Every text can be read: a contrast of 4.5 or more, in both themes, also after a switch while it is open.</summary>
        [AvaloniaTest]
        public void EveryText_CanBeRead_InBothThemes()
        {
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            Open(true);
            _traffic.Load("NONE", new byte[0]);
            _traffic.Load("GAME", new byte[] { 0x01, 0x08, 0x41, 0x42 });
            _works = false;
            Click("Recording");
            _window.Choose(2);
            AssertReadable("dark");
            _window.Choose(1);
            AssertReadable("dark, a failed one chosen");

            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Light, persist: false);
            Refresh();
            AssertReadable("light, a failed one chosen");
            _window.Choose(2);
            AssertReadable("light");
        }

        /// <summary>At its smallest size no button, box or heading runs out of the window or loses letters.</summary>
        [AvaloniaTest]
        public void AtItsSmallest_NothingIsCutOff()
        {
            Open(true);
            _traffic.Load("GAME", new byte[] { 0x01, 0x08, 0x41, 0x42 });
            _traffic.Load("NONE", new byte[0]);
            _window.Width = _window.MinWidth;
            _window.Height = _window.MinHeight;
            Refresh();

            Rect inside = new Rect(_window.ClientSize);
            List<Control> parts = PartsOf<Control>();
            int seen = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                if (!(parts[i] is Button || parts[i] is ComboBox || parts[i] is CheckBox) || parts[i].TemplatedParent != null || !parts[i].IsEffectivelyVisible)
                {
                    continue;
                }
                seen++;
                Point corner = global::Avalonia.VisualExtensions.TranslatePoint(parts[i], new Point(parts[i].Bounds.Width, parts[i].Bounds.Height), _window)!.Value;
                Assert.That(corner.X <= inside.Right && corner.Y <= inside.Bottom, Is.True, parts[i] + " ends at " + corner + " in " + inside);
                Assert.That(parts[i].Bounds.Width + 0.5, Is.GreaterThanOrEqualTo(parts[i].DesiredSize.Width - parts[i].Margin.Left - parts[i].Margin.Right), parts[i].ToString());
            }
            Assert.That(seen, Is.GreaterThanOrEqualTo(11));

            List<TextBlock> texts = PartsOf<TextBlock>();
            int words = 0;
            for (int i = 0; i < texts.Count; i++)
            {
                if (texts[i].IsEffectivelyVisible && !string.IsNullOrEmpty(texts[i].Text))
                {
                    words++;
                    Assert.That(texts[i].TextLayout.TextLines[0].HasCollapsed, Is.False, "\"" + texts[i].Text + "\" is cut");
                }
            }
            Assert.That(words, Is.GreaterThan(30));
            Assert.That(_window.LinesPanel.View.Bounds.Height, Is.GreaterThanOrEqualTo(150), "the lines have room");
        }

        private void Open(bool tracing)
        {
            _trace.SetTracing(tracing);
            _window = new IecBusWindow(_engine, Run);
            _window.Show();
            Refresh();
        }

        private void Refresh()
        {
            _window.RefreshNow();
            _window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        private bool Run(string commandLine, out string answer)
        {
            _commands.Add(commandLine);
            answer = _answer;
            return _works;
        }

        private int[] Ids()
        {
            int[] ids = new int[_window.ShownTransfers.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = _window.ShownTransfers[i].Id;
            return ids;
        }

        // Clicks the first button that has these words on it.
        private void Click(string words)
        {
            List<Button> buttons = PartsOf<Button>();
            for (int i = 0; i < buttons.Count; i++)
            {
                List<TextBlock> texts = PartsOf<TextBlock>(buttons[i]);
                if (buttons[i].IsEffectivelyVisible && texts.Count > 0 && texts[0].Text == words)
                {
                    buttons[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    _window.UpdateLayout();
                    return;
                }
            }
            Assert.Fail("no button " + words);
        }

        private List<string> VisibleTexts() => VisibleTexts(_window);

        private List<string> VisibleTexts(Visual root)
        {
            _window.UpdateLayout();
            List<string> words = new List<string>();
            List<TextBlock> texts = PartsOf<TextBlock>(root);
            for (int i = 0; i < texts.Count; i++)
            {
                if (texts[i].IsEffectivelyVisible && !string.IsNullOrEmpty(texts[i].Text)) words.Add(texts[i].Text!);
            }
            return words;
        }

        // Each text against the nearest ground behind it.
        private void AssertReadable(string when)
        {
            _window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            List<TextBlock> texts = PartsOf<TextBlock>();
            int seen = 0;
            for (int i = 0; i < texts.Count; i++)
            {
                if (!texts[i].IsEffectivelyVisible || string.IsNullOrEmpty(texts[i].Text) || !texts[i].IsEffectivelyEnabled) continue;
                Color ground = Colors.Transparent;
                for (Visual? at = texts[i]; at != null && ground.A < 255; at = global::Avalonia.VisualTree.VisualExtensions.GetVisualParent(at))
                {
                    IBrush? brush = at is Border border ? border.Background
                        : at is global::Avalonia.Controls.Presenters.ContentPresenter presenter ? presenter.Background
                        : at is Window window ? window.Background : null;
                    if (brush is ISolidColorBrush solid && solid.Color.A == 255 && solid.Opacity == 1) ground = solid.Color;
                }
                seen++;
                Color text = ((ISolidColorBrush)texts[i].Foreground!).Color;
                Assert.That(UiContrast.Of(text, ground), Is.GreaterThanOrEqualTo(4.5), when + ": " + texts[i].Text + " is " + text + " on " + ground);
            }
            Assert.That(seen, Is.GreaterThan(30));
        }

        private List<T> PartsOf<T>()
            where T : class => PartsOf<T>(_window);

        private static List<T> PartsOf<T>(Visual root)
            where T : class
        {
            List<T> parts = new List<T>();
            using IEnumerator<Visual> all = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).GetEnumerator();
            while (all.MoveNext())
            {
                if (all.Current is T part) parts.Add(part);
            }
            return parts;
        }

        // A clock that counts on, so the changes lie apart in the picture.
        private sealed class IecMachine : StubMachine, IIecBusMachine
        {
            public readonly IECBus Iec = new IECBus();
            private ulong _now;

            public IecMachine()
                : base(new SystemBus())
            {
                DebugBuses.Clock = () => _now += 20;
                DebugBuses.Register("IEC", BusKind.Iec, Iec);
            }

            public IReadOnlyList<IecDeviceKindInfo> AvailableIecKinds { get; } = new[]
            {
                new IecDeviceKindInfo("1541", "Commodore 1541", IecDeviceCategory.Drive, 8, 11, new[] { ".d64" }, false),
            };

            public IReadOnlyList<IecDeviceSlotInfo> IecDevices { get; } = new[] { new IecDeviceSlotInfo(8, "1541", "Commodore 1541") };

            public bool AttachIecDevice(int deviceNumber, string kindId) => false;

            public bool DetachIecDevice(int deviceNumber) => false;
        }
    }
}
