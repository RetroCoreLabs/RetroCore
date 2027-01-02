//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using RetroCore.Abstractions.Storage;
using RetroCore.Desktop.Themes;
using RetroCore.Machines.AppleII;
using RetroCore.Machines.BBCMicro;
using RetroCore.Machines.Dragon;
using RetroCore.Machines.ZXSpectrum;
using RetroCore.Machines.ZXSpectrum.Tape;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The cassette row of the Storage window: the same keys, bar, time and state for every machine with a deck, and
    /// a click on a key really works the deck of the machine.
    /// </summary>
    /// <remarks>
    /// The machines are real ones, built without running them: the row only needs their decks. The window gets no
    /// machine thread here, so a key runs at once on the test's thread. The row also reads its deck twice a second
    /// from a timer; that is not tested here, because the clock of the headless window system never fires a
    /// <c>DispatcherTimer</c>. Where a test moves the tape itself, it clicks a key that changes nothing to have the
    /// row read the deck.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class StorageWindowTapeRowTests
    {
        private const double TestWidth = 1000.0;
        private const double TestHeight = 640.0;

        private static void PumpFor(int milliseconds)
        {
            System.DateTime end = System.DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (System.DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
        }

        private static StorageWindow Show(IStorageMountable machine)
        {
            StorageWindow window = new StorageWindow(machine);
            window.Show();
            window.Measure(new Size(TestWidth, TestHeight));
            window.Arrange(new Rect(0, 0, TestWidth, TestHeight));
            PumpFor(200);
            return window;
        }

        // The control of the cassette row with a name; fails when there is none or more than one.
        private static T Named<T>(Window window, string name)
            where T : Control
        {
            List<T> all = new List<T>();
            LogicalTreeSearch.Collect(window, all);
            T? found = null;
            int count = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Name == name)
                {
                    found = all[i];
                    count++;
                }
            }
            Assert.That(count, Is.EqualTo(1), "controls named " + name);
            return found!;
        }

        private static void Click(Window window, string name)
        {
            Named<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpFor(30);
        }

        // A Dragon tape of two programs: for each a leader, a name block and a stand-in for the rest.
        private static byte[] DragonTape()
        {
            List<byte> bytes = new List<byte>();
            AddDragonProgram(bytes, "FIRST");
            AddDragonProgram(bytes, "SECOND");
            return bytes.ToArray();
        }

        private static void AddDragonProgram(List<byte> bytes, string name)
        {
            for (int i = 0; i < 128; i++) bytes.Add(0x55);
            bytes.Add(0x3C);
            bytes.Add(0x00);
            bytes.Add(15);
            int sum = 15;
            for (int i = 0; i < 15; i++)
            {
                byte value = i < 8 ? (byte)(i < name.Length ? name[i] : ' ') : (byte)0;
                bytes.Add(value);
                sum += value;
            }
            bytes.Add((byte)sum);
            bytes.Add(0x55);
            for (int i = 0; i < 900; i++) bytes.Add((byte)i);
        }

        // A Spectrum tape of two programs, each a header and a data block.
        private static byte[] SpectrumTape()
        {
            return TapFile.Write(new[] { SpectrumHeader("MANIC"), TapFile.MakeBlock(0xFF, new byte[300]), SpectrumHeader("LEVEL2"), TapFile.MakeBlock(0xFF, new byte[500]) });
        }

        private static byte[] SpectrumHeader(string name)
        {
            byte[] body = new byte[17];
            for (int i = 0; i < 10; i++) body[1 + i] = (byte)(i < name.Length ? name[i] : ' ');
            return TapFile.MakeBlock(0x00, body);
        }

        /// <summary>
        /// The Dragon's row has all five keys, each with a tip in words, the time and the state, and a click on each
        /// key does to the deck what the key says.
        /// </summary>
        [AvaloniaTest]
        public void DragonRow_HasEveryKey_AndAClickWorksTheDeck()
        {
            Dragon32Machine machine = new Dragon32Machine();
            Assert.That(machine.Storage.Mount("tape", 0, new MemoryStream(DragonTape()), "two.cas", false), Is.True);
            ITapeTransport deck = machine.Cassette;
            StorageWindow window = Show(machine);
            try
            {
                string[] keys = { "TapeRewind", "TapePlay", "TapeStop", "TapeRecord", "TapeEnd" };
                for (int i = 0; i < keys.Length; i++)
                {
                    Button key = Named<Button>(window, keys[i]);
                    Assert.That(key.IsVisible, Is.True, keys[i]);
                    Assert.That(ToolTip.GetTip(key) as string, Is.Not.Null.And.Not.Empty, keys[i] + " says what it does");
                }

                TextBlock state = Named<TextBlock>(window, "TapeState");
                string length = TapeDecks.TimeText(deck.LengthSeconds);
                Assert.That(state.Text, Is.EqualTo("0:00 / " + length + "   Ready, the computer starts the tape   FIRST"));

                Click(window, "TapeStop");
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
                Assert.That(state.Text, Does.Contain("Stopped"));

                Click(window, "TapePlay");
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Waiting));
                Assert.That(state.Text, Does.Contain("Ready, the computer starts the tape"));

                // With the motor on, as during CLOAD, the same key is "Playing" and "Recording".
                machine.Cassette.StartCasetteMotor(0);
                Click(window, "TapeStop");
                Click(window, "TapePlay");
                Assert.That(state.Text, Does.Contain("Playing"));
                Click(window, "TapeRecord");
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Recording));
                Assert.That(state.Text, Does.Contain("Recording"));
                Click(window, "TapePlay");
                machine.Cassette.StopCasetteMotor(0);

                Click(window, "TapeEnd");
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
                Assert.That(state.Text, Is.EqualTo(length + " / " + length + "   At the end   SECOND"));
                Slider bar = Named<Slider>(window, "TapeBar");
                Assert.That(bar.Maximum, Is.EqualTo(deck.LengthSeconds));
                Assert.That(bar.Value, Is.EqualTo(deck.LengthSeconds), "the bar is the time");

                Click(window, "TapeRewind");
                Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));
                Assert.That(bar.Value, Is.EqualTo(0.0));

                // The list of the programs on the tape, and the box.
                ComboBox places = Named<ComboBox>(window, "TapePlaces");
                Assert.That(places.IsVisible, Is.True);
                Assert.That(places.ItemCount, Is.EqualTo(2));
                double second = deck.GetBlock(1).StartSeconds;
                Assert.That(places.Items[1], Is.EqualTo(TapeDecks.TimeText(second) + "  SECOND"));
                places.SelectedIndex = 1;
                PumpFor(30);
                Assert.That(deck.PositionSeconds, Is.EqualTo(second));
                Assert.That(state.Text, Does.EndWith("SECOND"));

                TextBox box = Named<TextBox>(window, "TapeGoTo");
                box.Text = "first";
                box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                PumpFor(30);
                Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));
                Assert.That(box.Text, Is.Empty, "a move that worked empties the box");

                box.Text = "0:02";
                box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                PumpFor(30);
                Assert.That(deck.PositionSeconds, Is.InRange(1.99, 2.0));

                box.Text = "nothing like it";
                box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                PumpFor(30);
                Assert.That(deck.PositionSeconds, Is.InRange(1.99, 2.0), "a text that names nothing leaves the tape");
                Assert.That(box.Text, Is.EqualTo("nothing like it"), "and stays in the box");

                // Dragging the bar moves the tape.
                bar.Value = 1.0;
                PumpFor(30);
                Assert.That(deck.PositionSeconds, Is.InRange(0.99, 1.0));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// A read-only tape has no record key in its row.
        /// </summary>
        [AvaloniaTest]
        public void AReadOnlyDragonTape_HasNoRecordKey()
        {
            string path = Path.Combine(Path.GetTempPath(), "RetroCoreTapeRow-" + System.Guid.NewGuid().ToString("N") + ".cas");
            File.WriteAllBytes(path, DragonTape());
            Dragon32Machine machine = new Dragon32Machine();
            Assert.That(machine.Storage.MountFile("tape", 0, path, true), Is.True);
            StorageWindow window = Show(machine);
            try
            {
                Assert.That(Named<Button>(window, "TapeRecord").IsVisible, Is.False);
                Assert.That(Named<Button>(window, "TapePlay").IsVisible, Is.True);
                Assert.That(Named<TextBlock>(window, "TapeNote").Text, Does.Contain("read-only"));
            }
            finally
            {
                window.Close();
                machine.Storage.Unmount("tape", 0);
                File.Delete(path);
            }
        }

        /// <summary>
        /// The Spectrum's row has play and stop and no record key, says where SAVE goes, and shows the real time and
        /// the name of the program.
        /// </summary>
        [AvaloniaTest]
        public void SpectrumRow_PlaysAndStops_AndSaysWhereSaveGoes()
        {
            ZXSpectrumMachine machine = new ZXSpectrumMachine("48k");
            Assert.That(machine.PutTapeIn("game.tap", SpectrumTape(), play: false, out string problem), Is.True, problem);
            ITapeTransport deck = machine.TapeDeck;
            StorageWindow window = Show(machine);
            try
            {
                Assert.That(Named<Button>(window, "TapeRecord").IsVisible, Is.False, "the Spectrum's deck records by itself");
                TextBlock note = Named<TextBlock>(window, "TapeNote");
                Assert.That(note.IsVisible, Is.True);
                Assert.That(note.Text, Does.Contain("saved-001.tap"));

                TextBlock state = Named<TextBlock>(window, "TapeState");
                Assert.That(state.Text, Is.EqualTo("0:00 / " + TapeDecks.TimeText(deck.LengthSeconds) + "   Stopped   MANIC"));

                Click(window, "TapePlay");
                Assert.That(machine.TapeDeck.IsPlaying, Is.True, "a click on play starts the tape");
                Assert.That(state.Text, Does.Contain("Playing"));

                // Three seconds of tape later; play on a playing tape changes nothing and has the row read the deck.
                machine.TapeDeck.Advance(3 * 3_500_000);
                Click(window, "TapePlay");
                Assert.That(state.Text, Does.StartWith("0:03 / "));
                Assert.That(Named<Slider>(window, "TapeBar").Value, Is.EqualTo(3.0));

                Click(window, "TapeStop");
                Assert.That(machine.TapeDeck.IsPlaying, Is.False);
                Assert.That(state.Text, Does.Contain("Stopped"));

                ComboBox places = Named<ComboBox>(window, "TapePlaces");
                Assert.That(places.ItemCount, Is.EqualTo(2));
                places.SelectedIndex = 1;
                PumpFor(30);
                Assert.That(machine.TapeDeck.Position, Is.EqualTo(2), "the third block is the header LEVEL2");
                Assert.That(state.Text, Does.EndWith("LEVEL2"));

                Click(window, "TapeEnd");
                Assert.That(state.Text, Does.Contain("At the end"));
                Click(window, "TapeRewind");
                Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The BBC Micro and the Apple II, whose decks have no byte counter, get the same row.
        /// </summary>
        [AvaloniaTest]
        public void BbcAndAppleRows_AreThere_AndFollowTheDeck()
        {
            BBCMicroMachine bbc = new BBCMicroMachine();
            StorageWindow window = Show(bbc);
            try
            {
                TextBlock state = Named<TextBlock>(window, "TapeState");
                Assert.That(state.Text, Is.EqualTo("No tape"));
                Assert.That(Named<Slider>(window, "TapeBar").IsEnabled, Is.False);
                Assert.That(Named<Button>(window, "TapeRecord").IsVisible, Is.False);
                Assert.That(Named<ComboBox>(window, "TapePlaces").IsVisible, Is.False);
                Click(window, "TapePlay");
                Assert.That(bbc.Cassette.MotorRunning, Is.False, "play with no tape does nothing");

                // A tape that goes in plays; play on a playing tape changes nothing and has the row read the deck.
                bbc.Cassette.LoadFromBytes(BbcTape());
                Assert.That(bbc.Cassette.MotorRunning, Is.True);
                Click(window, "TapePlay");
                Assert.That(state.Text, Is.EqualTo("0:00 / 0:05   Playing"));
                Assert.That(Named<Slider>(window, "TapeBar").IsEnabled, Is.True);
                Click(window, "TapeStop");
                Assert.That(bbc.Cassette.MotorRunning, Is.False);
                Assert.That(state.Text, Is.EqualTo("0:00 / 0:05   Stopped"));
                Click(window, "TapePlay");
                Assert.That(bbc.Cassette.MotorRunning, Is.True);
            }
            finally
            {
                window.Close();
            }

            AppleIIMachine apple = new AppleIIPlusMachine();
            apple.Cassette.MountPayload(new byte[] { 0xA9, 0x01, 0x60 });
            window = Show(apple);
            try
            {
                Assert.That(Named<TextBlock>(window, "TapeState").Text, Does.Contain("Playing"));
                Assert.That(Named<Button>(window, "TapeRecord").IsVisible, Is.False, "a tape with something on it is only played");
                Click(window, "TapeStop");
                Assert.That(((ITapeTransport)apple.Cassette).State, Is.EqualTo(TapeDeckState.Stopped));
                Assert.That(Named<TextBlock>(window, "TapeState").Text, Does.Contain("Stopped"));
            }
            finally
            {
                window.Close();
            }
        }

        // A UEF file with one chunk of 600 data bytes: five seconds.
        private static byte[] BbcTape()
        {
            List<byte> b = new List<byte>();
            string mark = "UEF File!";
            for (int i = 0; i < mark.Length; i++) b.Add((byte)mark[i]);
            b.Add(0x00);
            b.Add(0x0A);
            b.Add(0x00);
            b.Add(0x00);
            b.Add(0x01);
            b.Add(600 & 0xFF);
            b.Add(600 >> 8);
            b.Add(0);
            b.Add(0);
            for (int i = 0; i < 600; i++) b.Add((byte)i);
            return b.ToArray();
        }

        /// <summary>
        /// Draws the cassette rows of the Dragon and the Spectrum, in the dark and the light theme, into PNG files in
        /// the test work folder under <c>screenshots</c>. Run by name to look at the row.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Writes screenshots for a person to look at.")]
        public void TapeRow_Screenshots()
        {
            string outDir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
            Directory.CreateDirectory(outDir);
            string[] themes = { "dark", "light" };
            try
            {
                for (int t = 0; t < themes.Length; t++)
                {
                    ThemeManager.Instance.ApplyTheme(t == 0 ? BuiltInThemes.Dark : BuiltInThemes.Light, persist: false);

                    Dragon32Machine dragon = new Dragon32Machine();
                    Assert.That(dragon.Storage.Mount("tape", 0, new MemoryStream(DragonTape()), "two.cas", false), Is.True);
                    ((ITapeTransport)dragon.Cassette).SeekSeconds(3);
                    dragon.Cassette.StartCasetteMotor(0);
                    ((ITapeTransport)dragon.Cassette).Record();
                    SaveShot(dragon, Path.Combine(outDir, "tape-row-dragon-" + themes[t] + ".png"));

                    ZXSpectrumMachine spectrum = new ZXSpectrumMachine("48k");
                    Assert.That(spectrum.PutTapeIn("game.tap", SpectrumTape(), play: true, out string problem), Is.True, problem);
                    spectrum.TapeDeck.Advance(9 * 3_500_000);
                    SaveShot(spectrum, Path.Combine(outDir, "tape-row-spectrum-" + themes[t] + ".png"));

                    BBCMicroMachine bbc = new BBCMicroMachine();
                    SaveShot(bbc, Path.Combine(outDir, "tape-row-bbc-no-tape-" + themes[t] + ".png"));
                }
            }
            finally
            {
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            }
            TestContext.Out.WriteLine("Screenshots in " + outDir);
        }

        private static void SaveShot(IStorageMountable machine, string path)
        {
            StorageWindow window = new StorageWindow(machine);
            try
            {
                window.Width = TestWidth;
                window.Height = 560;
                window.Show();
                PumpFor(300);
                global::Avalonia.Media.Imaging.WriteableBitmap? frame = global::Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
                Assert.That(frame, Is.Not.Null, "the headless renderer gave no frame");
                frame!.Save(path);
                TestContext.Out.WriteLine("Saved " + path);
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }
    }
}
