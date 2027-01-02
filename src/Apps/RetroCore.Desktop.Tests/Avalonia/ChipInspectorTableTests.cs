//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Abstractions.Chips;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Themes;
using RetroCore.Hosting;

using NUnit.Framework;

using DescriptionAttribute = System.ComponentModel.DescriptionAttribute;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The register table of the Chip Inspector: nothing is cut off, a live refresh moves nothing, bits read as a data sheet
    /// writes them, and a machine that is busy when the window opens is asked again.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class ChipInspectorTableTests
    {
        private const int WideWindow = 1240;
        private const int NarrowWindow = 820;
        private const int WindowHeight = 600;
        private const int LimitMs = 20000;

        private const string LongText = "A description that is much longer than the room beside the values, so that it has to go on to a second line in every window";

        /// <summary>
        /// Two banks at addresses, and registers behind a number.
        /// </summary>
        [Chip(0, Name = "FAKE-BANKS", Manufacturer = "TestCorp", Year = 1985)]
        [ChipRegisterMap(typeof(FrontRegister), RegionName = "Front bank")]
        [ChipRegisterMap(typeof(BackRegister), RegionName = "Back bank", BaseOffset = 8)]
        private sealed class BankedChip : IIODevice
        {
            public readonly byte[] Regs = new byte[16];

            public string Name => "FAKE-BANKS";
            public string ChipType => "BANKS";
            public bool IsEnabled { get; set; } = true;
            public uint StartPort => 0x200;
            public uint EndPort => 0x20F;

            public byte ReadPort(uint port) => throw new InvalidOperationException("the inspector must never make a real read");
            public byte PeekPort(uint port) => Regs[port - StartPort];
            public void WritePort(uint port, byte value) => Regs[port - StartPort] = value;
            public bool IsMappedPort(uint port) => port >= StartPort && port <= EndPort;
            public void Reset() { }
        }

        /// <summary>
        /// A device with nothing described, on the bus before the other one.
        /// </summary>
        private sealed class PlainDevice : IIODevice
        {
            public string Name => "Plain device";
            public string ChipType => "PLAIN";
            public bool IsEnabled { get; set; } = true;
            public uint StartPort => 0x100;
            public uint EndPort => 0x100;

            public byte ReadPort(uint port) => 0;

            public byte PeekPort(uint port) => ReadPort(port);
            public void WritePort(uint port, byte value) { }
            public bool IsMappedPort(uint port) => port == StartPort;
            public void Reset() { }
        }

        private enum FrontRegister
        {
            [Description(LongText)]
            [ChipRegisterBits(typeof(ModeBits), Access = RegisterAccess.ReadWrite)]
            Mode = 0,

            [Description("Counts down")]
            [ChipRegisterBits(null, Access = RegisterAccess.ReadHasSideEffects)]
            Counter = 1,

            [Description("Command")]
            [ChipRegisterBits(null, Access = RegisterAccess.WriteOnly)]
            Action = 2,
        }

        private enum BackRegister
        {
            [Description("Status")]
            [ChipRegisterBits(null, Access = RegisterAccess.ReadOnly)]
            Status = 0,
        }

        [Flags]
        private enum ModeBits : byte
        {
            [Description("On")]
            Enable = 1 << 0,

            [Description("Speed, 0 to 15")]
            Speed = 0x1E,

            [Description("Ready")]
            Ready = 1 << 7,
        }

        /// <summary>
        /// The window over a machine with the chip, open at the given width.
        /// </summary>
        private static ChipInspectorWindow Open(EmulationEngine engine, int width)
        {
            ChipInspectorWindow window = new ChipInspectorWindow(engine) { Width = width, Height = WindowHeight };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            return window;
        }

        private static EmulationEngine EngineWith(BankedChip chip)
        {
            EmulationEngine engine = new EmulationEngine();
            RetroCore.SystemBus.SystemBus bus = new RetroCore.SystemBus.SystemBus();
            bus.AttachIODevice(new PlainDevice());
            bus.AttachIODevice(chip);
            engine.AttachMachine(new StubMachine(bus));
            return engine;
        }

        private static void Close(Window window, EmulationEngine engine)
        {
            window.Close();
            engine.DetachMachine();
        }

        // Every text in the window, to tell from a failed test what the user would have seen.
        private static string TextsOf(Window window)
        {
            System.Text.StringBuilder texts = new System.Text.StringBuilder();
            IEnumerator<ILogical> all = window.GetLogicalDescendants().GetEnumerator();
            while (all.MoveNext())
            {
                if (all.Current is TextBlock block && !string.IsNullOrEmpty(block.Text)) texts.Append(block.Text).Append(" | ");
            }
            return texts.ToString();
        }

        private static void Press(Window window, string words)
        {
            IEnumerator<ILogical> all = window.GetLogicalDescendants().GetEnumerator();
            while (all.MoveNext())
            {
                if (all.Current is not Button button || !Equals(button.Content, words)) continue;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                return;
            }
            Assert.Fail("no button " + words);
        }

        [AvaloniaTest]
        public void TheWindowOpensOnAChipWithRegisters()
        {
            BankedChip chip = new BankedChip();
            EmulationEngine engine = EngineWith(chip);
            ChipInspectorWindow window = Open(engine, WideWindow);
            try
            {
                Assert.That(window.ListedChips[0], Is.SameAs(chip), "the chip without registers is first on the bus and last in the list");
                Assert.That(window.ListedChips.Count, Is.EqualTo(2));
                Assert.That(window.RegisterRowCount, Is.EqualTo(4));
                Assert.That(window.Table.SectionTitles, Is.EqualTo(new[] { "Front bank", "Back bank" }));
            }
            finally
            {
                Close(window, engine);
            }
        }

        [AvaloniaTest]
        [TestCase(WideWindow)]
        [TestCase(NarrowWindow)]
        public void NoDescriptionIsCutOff(int width)
        {
            EmulationEngine engine = EngineWith(new BankedChip());
            ChipInspectorWindow window = Open(engine, width);
            try
            {
                TextBlock? text = null;
                IEnumerator<ILogical> all = window.Table.GetLogicalDescendants().GetEnumerator();
                while (all.MoveNext())
                {
                    if (all.Current is TextBlock block && block.Text == LongText) text = block;
                }
                Assert.That(text, Is.Not.Null);
                Point? end = text!.TranslatePoint(new Point(text.Bounds.Width, 0), window.Table);
                Assert.That(end, Is.Not.Null);
                Assert.That(end!.Value.X, Is.LessThanOrEqualTo(window.Table.Bounds.Width), "the text ends inside the table");
                Assert.That(text.TextLayout.TextLines.Count, Is.GreaterThan(1), "it goes on to a second line");
                Assert.That(text.TextLayout.WidthIncludingTrailingWhitespace, Is.LessThanOrEqualTo(text.Bounds.Width + 1));
                Assert.That(text.Bounds.Height, Is.GreaterThanOrEqualTo(text.TextLayout.Height - 1), "every line has its height");
                Assert.That(window.Table.DescriptionBeside, Is.EqualTo(width == WideWindow));
            }
            finally
            {
                Close(window, engine);
            }
        }

        [AvaloniaTest]
        public void RefreshKeepsTheRowsTheOpenBitsTheScrollPositionAndTheMarks()
        {
            BankedChip chip = new BankedChip();
            EmulationEngine engine = EngineWith(chip);
            ChipInspectorWindow window = Open(engine, NarrowWindow);
            try
            {
                window.Height = 420;
                window.ShowBits(0, true);
                Dispatcher.UIThread.RunJobs();
                window.Table.Scroll.Offset = new Vector(0, 40);
                Dispatcher.UIThread.RunJobs();
                Assert.That(window.Table.Scroll.Offset.Y, Is.EqualTo(40), "the table is long enough to scroll");
                ChipRegisterRow row = window.Table.Rows[1];
                double top = row.Root.Bounds.Top;

                chip.Regs[1] = 0x55;
                Press(window, "Refresh");

                Assert.That(window.Table.Rows[1], Is.SameAs(row));
                Assert.That(row.Hex.Text, Is.EqualTo("0x55"));
                Assert.That(row.IsChanged, Is.True, "the mark stays until the tracking is reset");
                Assert.That(row.Root.Bounds.Top, Is.EqualTo(top), "no row moved");
                Assert.That(window.Table.Rows[0].BitsShown, Is.True);
                Assert.That(window.Table.Scroll.Offset.Y, Is.EqualTo(40));

                Press(window, "Reset tracking");
                Assert.That(row.IsChanged, Is.False);
            }
            finally
            {
                Close(window, engine);
            }
        }

        [AvaloniaTest]
        public void BitsAreShownFromTheHighestDownWithTheValueOfAField()
        {
            BankedChip chip = new BankedChip();
            chip.Regs[0] = 0x96;    // Ready, speed 11, not enabled
            EmulationEngine engine = EngineWith(chip);
            ChipInspectorWindow window = Open(engine, WideWindow);
            try
            {
                window.ShowBits(0, true);
                ChipBitList bits = window.Table.Rows[0].Bits!;
                Assert.That(bits.LineCount, Is.EqualTo(3));
                Assert.That(bits.LineText(0), Is.EqualTo("7 1 Ready"));
                Assert.That(bits.LineText(1), Is.EqualTo("4–1 0xB Speed"));
                Assert.That(bits.LineText(2), Is.EqualTo("0 0 Enable"));

                chip.Regs[0] = 0x05;
                window.RefreshSelected();
                Assert.That(bits.LineText(0), Is.EqualTo("7 0 Ready"));
                Assert.That(bits.LineText(1), Is.EqualTo("4–1 2 Speed"));
                Assert.That(bits.LineText(2), Is.EqualTo("0 1 Enable"));
            }
            finally
            {
                Close(window, engine);
            }
        }

        [AvaloniaTest]
        public void AClickOnAHeadingSortsInsideTheBanksAndALiveValueMovesNoRow()
        {
            BankedChip chip = new BankedChip();
            chip.Regs[0] = 9;
            chip.Regs[1] = 5;
            EmulationEngine engine = EngineWith(chip);
            ChipInspectorWindow window = Open(engine, WideWindow);
            try
            {
                ChipRegisterTable table = window.Table;
                Assert.That(table.ShownNames(), Is.EqualTo(new[] { "Mode", "Counter", "Action", "Status" }));
                table.SortBy(ChipRegisterTable.NameColumn);
                Assert.That(table.ShownNames(), Is.EqualTo(new[] { "Action", "Counter", "Mode", "Status" }));
                table.SortBy(ChipRegisterTable.ValueColumn);
                Assert.That(table.ShownNames(), Is.EqualTo(new[] { "Action", "Counter", "Mode", "Status" }));
                table.SortBy(ChipRegisterTable.ValueColumn);
                Assert.That(table.ShownNames(), Is.EqualTo(new[] { "Mode", "Counter", "Action", "Status" }), "the second click turns it round");

                chip.Regs[1] = 200;
                window.RefreshSelected();
                Assert.That(window.RegisterHexText(1), Is.EqualTo("0xC8"));
                Assert.That(table.ShownNames(), Is.EqualTo(new[] { "Mode", "Counter", "Action", "Status" }), "a new value moves no row");
            }
            finally
            {
                Close(window, engine);
            }
        }

        [AvaloniaTest]
        [TestCase(WideWindow)]
        [TestCase(NarrowWindow)]
        public void AColumnCanBeMadeWiderAndNarrower(int width)
        {
            EmulationEngine engine = EngineWith(new BankedChip());
            ChipInspectorWindow window = Open(engine, width);
            try
            {
                ChipRegisterTable table = window.Table;
                for (int column = ChipRegisterTable.AddressColumn; column < ChipRegisterTable.DescriptionColumn; column++)
                {
                    double before = table.WidthOf(column);
                    table.Widen(column, 30);
                    Dispatcher.UIThread.RunJobs();
                    Assert.That(CellWidth(table, column), Is.EqualTo(before + 30), "wider, column " + column);
                    table.Widen(column, -40);
                    Dispatcher.UIThread.RunJobs();
                    Assert.That(CellWidth(table, column), Is.EqualTo(Math.Max(40, before - 10)), "narrower, column " + column);
                }
            }
            finally
            {
                Close(window, engine);
            }
        }

        // The width that the first row really has, not the one the table remembers.
        private static double CellWidth(ChipRegisterTable table, int column)
        {
            Grid line = (Grid)((StackPanel)table.Rows[0].Root.Child!).Children[0];
            return line.ColumnDefinitions[column].ActualWidth;
        }

        [AvaloniaTest]
        public void AChipWithoutRegistersSaysSoInPlainWords()
        {
            EmulationEngine engine = EngineWith(new BankedChip());
            ChipInspectorWindow window = Open(engine, WideWindow);
            try
            {
                window.SelectChip(1);
                Dispatcher.UIThread.RunJobs();
                bool said = false;
                IEnumerator<ILogical> all = window.GetLogicalDescendants().GetEnumerator();
                while (all.MoveNext())
                {
                    if (all.Current is not TextBlock block || block.Text == null) continue;
                    said |= block.Text == "No registers to show" && block.IsEffectivelyVisible;
                    Assert.That(block.Text, Does.Not.Contain("[Chip"), "a user has no source code to change");
                }
                Assert.That(said, Is.True);
            }
            finally
            {
                Close(window, engine);
            }
        }

        /// <summary>
        /// A slow machine is often in the middle of a long piece of work when the window opens. The list came up empty then,
        /// and stayed so until Refresh was pressed.
        /// </summary>
        [AvaloniaTest]
        public async System.Threading.Tasks.Task AMachineThatIsBusyWhenTheWindowOpensIsAskedAgain()
        {
            BankedChip chip = new BankedChip();
            EmulationEngine engine = EngineWith(chip);
            using ManualResetEventSlim held = new ManualResetEventSlim(false);
            using ManualResetEventSlim release = new ManualResetEventSlim(false);
            Thread busy = new Thread(() => engine.Invoke(() =>
            {
                held.Set();
                release.Wait(LimitMs);
            }));
            busy.Start();
            Assert.That(held.Wait(LimitMs), Is.True);
            ChipInspectorWindow window = Open(engine, WideWindow);
            try
            {
                Assert.That(window.ListedChips.Count, Is.EqualTo(0), "the machine is held");
                Assert.That(window.Table.Scroll.IsVisible, Is.False, "no heading over an empty table");
                release.Set();
                Assert.That(busy.Join(LimitMs), Is.True);

                DateTime end = DateTime.UtcNow.AddMilliseconds(LimitMs);
                while (window.ListedChips.Count == 0 && DateTime.UtcNow < end)
                {
                    // Gives the thread back, so that the window's own timer runs.
                    await System.Threading.Tasks.Task.Delay(10);
                }
                Assert.That(window.ListedChips.Count, Is.EqualTo(2), TextsOf(window));
            }
            finally
            {
                release.Set();
                Close(window, engine);
            }
        }

        /// <summary>
        /// A first look that got no answer must not make every register look changed afterwards.
        /// </summary>
        [AvaloniaTest]
        public void TheFirstValueIsNotAChange()
        {
            BankedChip chip = new BankedChip();
            chip.Regs[1] = 7;
            ChipRegisterDescriptor counter = ChipRegisterInspection.DescribeRegisters(chip)[1];
            ChipRegisterRow row = new ChipRegisterRow(chip, counter, 0, 2, false, r => { });
            row.ResetBaseline();
            row.Apply(7);
            Assert.That(row.IsChanged, Is.False);
            row.Apply(8);
            Assert.That(row.IsChanged, Is.True);
        }

        /// <summary>
        /// A bit of a register that has never been read is not a zero.
        /// </summary>
        [AvaloniaTest]
        public void BitsNobodyHasReadShowNoValue()
        {
            BankedChip chip = new BankedChip();
            ChipRegisterDescriptor mode = ChipRegisterInspection.DescribeRegisters(chip)[0];
            ChipRegisterRow row = new ChipRegisterRow(chip, mode, 0, 2, false, r => { });
            row.ShowBits(true);
            Assert.That(row.Bits!.LineText(0), Is.EqualTo("7 — Ready"));
            Assert.That(row.IsKnown, Is.False);
            Assert.That(row.BinaryText, Is.Empty);

            row.Apply(0x80);
            Assert.That(row.Bits!.LineText(0), Is.EqualTo("7 1 Ready"));

            row.ApplyNotKnown("no answer");
            Assert.That(row.Bits!.LineText(0), Is.EqualTo("7 — Ready"));

            row.Apply(0x80);
            Assert.That(row.Bits!.LineText(0), Is.EqualTo("7 1 Ready"));
        }

        [AvaloniaTest]
        public void TheNameOfABitFieldStandsStillWhenItsValueGrows()
        {
            BankedChip chip = new BankedChip();
            EmulationEngine engine = EngineWith(chip);
            ChipInspectorWindow window = Open(engine, WideWindow);
            try
            {
                window.ShowBits(0, true);
                Dispatcher.UIThread.RunJobs();
                double before = LeftOf(window, "Speed");
                chip.Regs[0] = 0x1E;
                window.RefreshSelected();
                Dispatcher.UIThread.RunJobs();
                Assert.That(window.Table.Rows[0].Bits!.LineText(1), Is.EqualTo("4–1 0xF Speed"));
                Assert.That(LeftOf(window, "Speed"), Is.EqualTo(before));
            }
            finally
            {
                Close(window, engine);
            }
        }

        private static double LeftOf(Window window, string words)
        {
            IEnumerator<ILogical> all = window.GetLogicalDescendants().GetEnumerator();
            while (all.MoveNext())
            {
                if (all.Current is TextBlock block && block.Text == words) return block.Bounds.Left;
            }
            Assert.Fail("no text " + words);
            return 0;
        }

        [AvaloniaTest]
        public void AnOpenWindowFollowsAChangeOfTheme()
        {
            EmulationEngine engine = EngineWith(new BankedChip());
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            ChipInspectorWindow window = Open(engine, WideWindow);
            try
            {
                Color darkBack = ((ISolidColorBrush)window.Background!).Color;
                Color darkText = ((ISolidColorBrush)window.Table.Rows[0].Hex.Foreground!).Color;
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Light, persist: false);
                Dispatcher.UIThread.RunJobs();
                Assert.That(((ISolidColorBrush)window.Background!).Color, Is.Not.EqualTo(darkBack));
                Assert.That(((ISolidColorBrush)window.Table.Rows[0].Hex.Foreground!).Color, Is.Not.EqualTo(darkText));
            }
            finally
            {
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
                Close(window, engine);
            }
        }

        /// <summary>
        /// Two channels that the chip's data sheet calls A and B.
        /// </summary>
        [Chip(0, Name = "FAKE-LETTERED")]
        [ChipIndirectRegisterMap(typeof(ChannelRegister), ChannelCount = 2, ChannelNames = new[] { "channel A", "channel B" })]
        private sealed class LetteredChip : IIndirectRegisterFile
        {
            public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)(0x10 * (channel + 1) + registerIndex);
        }

        /// <summary>
        /// Two channels that the chip gives no names.
        /// </summary>
        [Chip(0, Name = "FAKE-NUMBERED")]
        [ChipIndirectRegisterMap(typeof(ChannelRegister), ChannelCount = 2)]
        private sealed class NumberedChip : IIndirectRegisterFile
        {
            public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)(0x10 * (channel + 1) + registerIndex);
        }

        private enum ChannelRegister
        {
            [Description("Status")]
            Status = 3,
        }

        private static void NoEdit(ChipRegisterRow row)
        {
        }

        [AvaloniaTest]
        public void ARowOfAChannelShowsTheNameTheChipGivesTheChannel()
        {
            LetteredChip chip = new LetteredChip();
            ChipRegisterTable table = new ChipRegisterTable();
            table.ShowRegisters(chip, ChipRegisterInspection.DescribeRegisters(chip), 2, false, NoEdit);

            Assert.That(table.ShownNames(), Is.EqualTo(new[] { "Status channel A", "Status channel B" }));
        }

        [AvaloniaTest]
        public void ARowOfAChannelWithoutANameShowsItsNumber()
        {
            NumberedChip chip = new NumberedChip();
            ChipRegisterTable table = new ChipRegisterTable();
            table.ShowRegisters(chip, ChipRegisterInspection.DescribeRegisters(chip), 2, false, NoEdit);

            Assert.That(table.ShownNames(), Is.EqualTo(new[] { "Status ch0", "Status ch1" }));
        }

        [Test]
        [TestCase(0x80ABCDEFUL, 32, false, "1000 0000 1010 1011\n1100 1101 1110 1111")]
        [TestCase(0x1234UL, 16, true, "0 001 001 000 110 100")]
        [TestCase(0xA5UL, 8, false, "1010 0101")]
        public void BinaryIsWrittenInGroups(ulong value, int bits, bool octal, string text)
        {
            Assert.That(ChipBitList.GroupedBinary(value, bits, octal), Is.EqualTo(text));
        }
    }
}
