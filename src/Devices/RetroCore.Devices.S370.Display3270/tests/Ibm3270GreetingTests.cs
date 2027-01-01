//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroIO.Protocols.Tn3270;
using ScreenModel = RetroIO.Protocols.Tn3270.Display3270;

namespace RetroCore.Devices.S370.Display3270.Tests
{
    /// <summary>
    /// The greeting screen a TN3270 client is shown when it connects (Ronny, 2026-12-07): RetroCore's
    /// own block, TK5's greeting file (herclogo.txt, the file TK5 ships) below it, and the channel
    /// side left exactly as it was (an empty device screen and Device End).
    /// </summary>
    [TestFixture]
    public sealed class Ibm3270GreetingTests
    {
        private const S370UnitStatus CeDe = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

        private Ibm3270Display _device = null!;
        private FakeStation _station = null!;
        private FakeSignals _signals = null!;
        private List<string> _problems = null!;
        private List<S370UnitStatus> _raised = null!;
        private long _now;
        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _device = new Ibm3270Display(new Ibm3270Settings { Port = 0, DeviceName = "0C0" });
            _signals = new FakeSignals();
            _device.Connect(_signals);
            _problems = new List<string>();
            _raised = new List<S370UnitStatus>();
            _device.Problem += m => _problems.Add(m);
            _device.StatusRaised += (d, s) => _raised.Add(s);
            _station = new FakeStation(_device)
            {
                ServerEndPoint = "127.0.0.1:3270",
                ClientEndPoint = "127.0.0.1:51234",
                TerminalType = "IBM-3279-2-E",
            };
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-greeting-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        [Test]
        public void A_model_4_client_on_a_model_2_display_gets_a_43_row_alternate_screen_and_model_2_again_after_it_goes()
        {
            _station.Model = 4;
            Connect();
            Assert.That(_device.Screen.AlternateRows, Is.EqualTo(43), "the display runs at the client's model");
            _device.StationDisconnected(_station);
            Tick();
            Assert.That(_device.Screen.AlternateRows, Is.EqualTo(24), "back to the model it was set up with");
        }

        [Test]
        public void A_client_that_connects_is_shown_our_block_with_its_own_addresses_and_the_device_number()
        {
            _device.Greeting = NewGreeting();
            Connect();

            Assert.That(_station.Sent.Count, Is.EqualTo(1), "one record: the greeting");
            Assert.That(_station.Sent[0][0], Is.EqualTo(Command3270.EraseWrite));
            Assert.That(_station.RowText(0), Does.StartWith(" RetroCore: 1.2.3 (abc123def456)  built: 2026-12-01 10:00 (file)"));
            Assert.That(_station.RowText(1), Does.StartWith(" Host     : TESTHOST  system: "));
            Assert.That(_station.RowText(2), Does.StartWith(" Date     : 2026-12-07 15:04:05 UTC+01:00"));
            Assert.That(_station.RowText(3), Does.StartWith(" Server   : 127.0.0.1:3270  client: 127.0.0.1:51234"));
            Assert.That(_station.RowText(4), Does.StartWith(" Machine  : IBM System/370 (generic), model 0158, CPU id 012345, 1 processor"));
            Assert.That(_station.RowText(5), Does.StartWith(" Device   : 0C0  terminal: 3279-2-E"));
            Assert.That(_station.Terminal.Lock, Is.EqualTo(KeyboardLock.None), "the keyboard is unlocked, as on the empty screen");
            Assert.That(_problems, Is.Empty);
        }

        [Test]
        public void The_channel_side_is_as_without_a_greeting_device_end_and_an_empty_device_screen()
        {
            _device.Greeting = NewGreeting();
            Connect();

            // Figure 3-6 part 1: Device End, and nothing else.
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
            Assert.That(_raised, Is.EqualTo(new[] { S370UnitStatus.DeviceEnd }));
            for (int a = 0; a < _device.Screen.Size; a++)
            {
                Assert.That(_device.Screen.GetByte(a), Is.EqualTo(0), "the device's own screen stays empty at " + a);
            }

            _device.ClearPendingStatus();

            // The operator presses Enter on the greeting: every field is protected and none is
            // modified, so the program reads the AID and the cursor only, as on an empty screen.
            Assert.That(_station.Press(Aid.Enter), Is.True);
            Tick();
            Assert.That(_station.LastKeyRecord, Is.EqualTo(new byte[] { Aid.Enter, 0x40, 0x40 }));
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.Attention));
            _device.ClearPendingStatus();

            // The program's first write replaces the greeting on the client.
            Assert.That(_device.Select(Ibm3274Command.ReadModified), Is.EqualTo(S370UnitStatus.None));
            Assert.That(_device.Execute(Ibm3274Command.ReadModified, new FakeDataPath(Array.Empty<byte>()), out _), Is.EqualTo(CeDe));
            S370UnitStatus write = EraseWrite(new byte[] { Wcc.KeyboardRestore, 0xC8, 0xC9 });   // "HI"
            Assert.That(write, Is.EqualTo(CeDe));
            Assert.That(_station.RowText(0), Does.StartWith("HI "), "an unformatted write from address 0");
            Assert.That(_station.RowText(3).Trim(), Is.Empty, "the Erase/Write cleared the greeting");
        }

        [Test]
        public void With_the_greeting_off_the_client_gets_the_empty_screen_as_before()
        {
            // The record without any greeting (the device made as before).
            Connect();
            byte[] before = _station.Sent[0];

            SetUp();
            Ibm3270Greeting greeting = NewGreeting();
            greeting.Enabled = false;
            _device.Greeting = greeting;
            Connect();

            Assert.That(_station.Sent.Count, Is.EqualTo(1));
            Assert.That(_station.Sent[0], Is.EqualTo(before));
            Assert.That(_station.RowText(0).Trim(), Is.Empty);
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
        }

        [Test]
        public void The_greeting_file_orders_and_variables_are_drawn_where_the_file_says()
        {
            Ibm3270GreetingScreen screen = new Ibm3270GreetingScreen();
            string[] lines =
            {
                "@ALIGN NONE",
                "@SBA 10,5",
                "@SF P",
                "Device",
                "@SF HP",
                "$(CUU) $(ccuu)",
                "@NL",
                "@SF I",
                "on $(HOSTNAME)",
                "@ALIGN CENTER",
                "MIDDLE",
                "@ALIGN RIGHT",
                "EDGE",
            };
            Assert.That(Ibm3270GreetingFile.Draw(lines, Lookup(NewGreeting()), screen, false), Is.True);
            ScreenModel client = Show(screen);

            // @SBA 10,5: the attribute at column 5, the text from 6; the next field one past the text.
            Assert.That(ScreenText.Row(client, 10).Substring(5, 15), Is.EqualTo(" Device 0C0 00c"));
            Assert.That(client.IsFieldAttribute((10 * 80) + 5), Is.True);
            Assert.That(client.GetByte((10 * 80) + 5) & 0x28, Is.EqualTo(0x20), "@SF P: protected, normal");
            Assert.That(client.GetByte((10 * 80) + 12) & 0x28, Is.EqualTo(0x28), "@SF HP: protected, intensified");

            // @NL: column 0 of the next row; @SF I: not protected.
            Assert.That(ScreenText.Row(client, 11), Does.StartWith(" on TESTHOST"));
            Assert.That(client.GetByte(11 * 80) & 0x20, Is.EqualTo(0), "@SF I: unprotected");

            // @ALIGN CENTER: (80 - 6) / 2 = 37 is the attribute; RIGHT: 80 - 4 - 1 = 75, so the text ends in the last column; each on its own row.
            Assert.That(ScreenText.Row(client, 11).Substring(37, 7), Is.EqualTo(" MIDDLE"), "same row: CENTER takes the row the position is on");
            Assert.That(ScreenText.Row(client, 12).Substring(75), Is.EqualTo(" EDGE"), "the whole text stands against the right edge");
            Assert.That(ScreenText.Row(client, 13).Trim(), Is.Empty, "nothing runs on into the next row");
            Assert.That(screen.Unfilled, Is.Empty);
        }

        [Test]
        public void A_variable_without_a_value_is_shown_by_its_name_and_reported()
        {
            System.IO.Directory.CreateDirectory(_folder);
            string file = Path.Combine(_folder, Ibm3270GreetingFile.FileName);
            File.WriteAllLines(file, new[] { "@SBA 8,0", "@ALIGN LEFT", "Subchannel $(SUBCHAN) set $(CSS) on $(CUU)" }, Encoding.Latin1);
            Ibm3270Greeting greeting = NewGreeting();
            greeting.File = file;
            _device.Greeting = greeting;
            Connect();

            Assert.That(_station.RowText(0), Does.StartWith(" RetroCore:"), "our block stays on top");
            Assert.That(_station.RowText(8), Does.StartWith(" Subchannel $(SUBCHAN) set $(CSS) on 0C0"));
            Assert.That(_problems, Has.Count.EqualTo(1));
            Assert.That(_problems[0], Does.Contain("$(SUBCHAN), $(CSS)"));
        }

        [Test]
        public void A_file_with_an_order_the_format_does_not_have_is_not_drawn_at_all()
        {
            Ibm3270GreetingScreen screen = new Ibm3270GreetingScreen();
            string[] lines = { "@ALIGN LEFT", "FIRST", "@BOX 3", "SECOND" };
            Assert.That(Ibm3270GreetingFile.Draw(lines, Lookup(NewGreeting()), screen, false), Is.False);
            Assert.That(screen.FieldCount, Is.EqualTo(0));
            Assert.That(screen.Problems[0], Does.Contain("line 3"));
        }

        [TestCase("@SBA 5")]
        [TestCase("@SBA -1,0")]
        [TestCase("@SBA 99999999999,0")]
        [TestCase("@SF X")]
        [TestCase("@ALIGN")]
        [TestCase("@ALIGN MIDDLE")]
        [TestCase("@")]
        public void A_file_with_a_bad_value_is_not_drawn_at_all(string bad)
        {
            Ibm3270GreetingScreen screen = new Ibm3270GreetingScreen();
            Assert.That(Ibm3270GreetingFile.Draw(new[] { "FIRST", bad }, Lookup(NewGreeting()), screen, false), Is.False);
            Assert.That(screen.FieldCount, Is.EqualTo(0));
            Assert.That(screen.Problems, Has.Count.EqualTo(1));
            Assert.That(screen.Problems[0], Does.Contain("line 2"));
        }

        [Test]
        public void A_text_outside_the_screen_is_left_out_and_one_too_long_is_cut_at_its_row()
        {
            string tooLong = new string('L', 90);
            string[] lines =
            {
                "@sba\t3 , 80", "RIGHT OF IT",
                "@SBA 24,0", "BELOW IT",
                "@SBA 2147483647,2147483647", "FAR BELOW", "@NL", "STILL BELOW",
                "@SBA 5,0", tooLong, "AFTER IT",
                "@SBA 7,75", "AB       ",
                "@align center", "@SBA 9,0", tooLong,
                "@ALIGN RIGHT", "@SBA 23,0", "LAST",
            };
            Ibm3270GreetingScreen screen = new Ibm3270GreetingScreen();
            Assert.That(Ibm3270GreetingFile.Draw(lines, Lookup(NewGreeting()), screen, false), Is.True);
            ScreenModel client = Show(screen);
            Assert.That(screen.FieldCount, Is.EqualTo(4));
            Assert.That(ScreenText.Row(client, 4).Trim(), Is.Empty);
            Assert.That(ScreenText.Row(client, 5), Is.EqualTo(" " + new string('L', 79)));
            Assert.That(ScreenText.Row(client, 6).Trim(), Is.Empty, "nothing runs on into the next row");
            Assert.That(ScreenText.Row(client, 7).Substring(75), Is.EqualTo(" AB  "));
            Assert.That(ScreenText.Row(client, 9), Is.EqualTo(" " + new string('L', 79)));
            Assert.That(ScreenText.Row(client, 23).Substring(75), Is.EqualTo(" LAST"), "right-aligned text fits on the last row too");
            Assert.That(screen.Problems, Has.Count.EqualTo(7), "five left out, two cut; the lost blanks are not worth a word");
        }

        [Test]
        public void A_file_shaped_like_tk5s_has_its_info_block_replaced_and_its_picture_on_rows_7_to_23()
        {
            // The shape of TK5's herclogo.txt: an information block of eight label/value rows, the
            // last without @NL, then @ALIGN LEFT and 17 lines of picture and credits.
            List<string> lines = new List<string> { "@ALIGN NONE", "@SBA 0,0" };
            for (int i = 0; i < 8; i++)
            {
                lines.Add("@SF P");
                lines.Add("Label " + i + "        :");
                lines.Add("@SF HP");
                lines.Add(i == 7 ? "$(SUBCHAN)" : "$(CSS):$(CCUU)");
                if (i < 7) lines.Add("@NL");
            }

            lines.Add("@SF P");
            lines.Add("@ALIGN LEFT");
            for (int i = 0; i < 17; i++)
            {
                lines.Add(i == 12 ? string.Empty : "    PICTURE LINE " + (i + 1).ToString("D2", System.Globalization.CultureInfo.InvariantCulture));
            }

            ScreenModel client = DrawWholeGreeting(lines.ToArray(), out Ibm3270GreetingScreen screen);
            AssertTk5Layout(client, screen, lines.ToArray());
        }

        [Test]
        [Explicit("Reads TK5's own herclogo.txt from the TK5 download in the machine's media folder (read only).")]
        public void The_real_tk5_greeting_file_fits_on_24_rows_below_our_block()
        {
            string zip = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "S370", "Downloads", "prince-webdesign.nl", "mvs-tk5.zip");
            Assert.That(File.Exists(zip), Is.True, "The TK5 download is not at " + zip);
            List<string> lines = new List<string>();
            using (ZipArchive archive = ZipFile.OpenRead(zip))
            {
                ZipArchiveEntry? entry = archive.GetEntry("mvs-tk5/herclogo.txt");
                Assert.That(entry, Is.Not.Null, "mvs-tk5/herclogo.txt is not in " + zip);
                using StreamReader reader = new StreamReader(entry!.Open(), Encoding.Latin1);
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    lines.Add(line);
                }
            }

            ScreenModel client = DrawWholeGreeting(lines.ToArray(), out Ibm3270GreetingScreen screen);
            for (int r = 0; r < 24; r++)
            {
                TestContext.Out.WriteLine(ScreenText.Row(client, r));
            }

            AssertTk5Layout(client, screen, lines.ToArray());
            Assert.That(ScreenText.Row(client, 7), Does.Contain("TTTTTTTTTTTT"));
            Assert.That(ScreenText.Row(client, 23), Does.Contain("see SYS2.JCLLIB(CREDITS)"));
        }

        /// <summary>
        /// Rows 0 to 5 are our block, row 6 is empty, and every line after the file's first
        /// <c>@ALIGN LEFT</c> is on its own row from row 7, its text from column 1, all of it on the
        /// screen; nothing of the file's information block is shown, and nothing is missing.
        /// </summary>
        private static void AssertTk5Layout(ScreenModel client, Ibm3270GreetingScreen screen, string[] lines)
        {
            Assert.That(screen.Problems, Is.Empty, "nothing left out");
            Assert.That(screen.Unfilled, Is.Empty, "the information block's $(CSS) and $(SUBCHAN) are not drawn, so not asked for");
            Assert.That(ScreenText.Row(client, 0), Does.StartWith(" RetroCore:"));
            Assert.That(ScreenText.Row(client, 5), Does.StartWith(" Device   : 0C0"));
            Assert.That(ScreenText.Row(client, 6).Trim(), Is.Empty);
            int first = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (string.Equals(lines[i], "@ALIGN LEFT", StringComparison.Ordinal))
                {
                    first = i + 1;
                    break;
                }
            }

            Assert.That(first, Is.GreaterThan(0));
            Assert.That(lines.Length - first, Is.EqualTo(17), "17 rows of picture: 7 to 23");
            for (int i = first; i < lines.Length; i++)
            {
                int row = 7 + i - first;
                string expected = lines[i];
                string shown = ScreenText.Row(client, row).Substring(1, expected.Length);
                for (int c = 0; c < expected.Length; c++)
                {
                    char want = CodePage.Cp037.TryFromUnicode(expected[c], out byte code) ? CodePage.Cp037.ToUnicode(code) : '?';
                    Assert.That(shown[c], Is.EqualTo(want), "row " + row + " column " + (c + 1) + ": '" + expected + "'");
                }
            }

            for (int r = 0; r < 24; r++)
            {
                Assert.That(ScreenText.Row(client, r), Does.Not.Contain("Label"), "the file's information block is not shown (row " + r + ")");
            }
        }

        /// <summary>The greeting with test values: a fixed clock, host and program.</summary>
        private static Ibm3270Greeting NewGreeting() => new Ibm3270Greeting
        {
            Enabled = true,
            MachineName = "IBM System/370 (generic)",
            CpuModel = "0158",
            CpuSerial = "012345",
            Processors = 1,
            Clock = () => new DateTimeOffset(2026, 12, 7, 15, 4, 5, TimeSpan.FromHours(1)),
            HostName = "TESTHOST",
            ProgramVersion = "1.2.3",
            ProgramCommit = "abc123def456",
            ProgramBuilt = "2026-12-01 10:00 (file)",
        };

        /// <summary>The variable lookup of a greeting for device 0C0 at the test's fixed time.</summary>
        private static Ibm3270GreetingVariableLookup Lookup(Ibm3270Greeting greeting) =>
            (string name, out string value) => greeting.TryVariable(name, "0C0", greeting.Clock(), out value);

        /// <summary>A client screen with the greeting record on it.</summary>
        private static ScreenModel Show(Ibm3270GreetingScreen screen)
        {
            ScreenModel client = new ScreenModel(24, 80, 24, 80);
            Assert.That(client.ProcessOutbound(screen.ToRecord()), Is.True, "the client takes the record");
            return client;
        }

        /// <summary>The whole greeting (our block and the file, written to a temp folder) as a client sees it.</summary>
        private ScreenModel DrawWholeGreeting(string[] lines, out Ibm3270GreetingScreen screen)
        {
            System.IO.Directory.CreateDirectory(_folder);
            string file = Path.Combine(_folder, Ibm3270GreetingFile.FileName);
            File.WriteAllLines(file, lines, Encoding.Latin1);
            Ibm3270Greeting greeting = NewGreeting();
            greeting.File = file;
            screen = greeting.Build("0C0", 2, _station);
            return Show(screen);
        }

        /// <summary>The client connects and the device takes it (machine thread ticks).</summary>
        private void Connect()
        {
            _device.StationConnected(_station);
            Tick();
        }

        /// <summary>A few machine-thread ticks: the device takes what the station queued.</summary>
        private void Tick()
        {
            for (int i = 0; i < 4; i++)
            {
                _now += 1000;
                _device.Clock(new SchedulerTick(_now, 0));
            }
        }

        /// <summary>An Erase/Write from the program, ticked until its Device End.</summary>
        private S370UnitStatus EraseWrite(byte[] stream)
        {
            Assert.That(_device.Select(Ibm3274Command.EraseWrite), Is.EqualTo(S370UnitStatus.None));
            S370UnitStatus ending = _device.Execute(Ibm3274Command.EraseWrite, new FakeDataPath(stream), out _);

            // The channel takes the channel end (no command chained); the Device End follows.
            _device.StatusTaken(ending, false);
            for (int i = 0; i < 4 && (_device.PendingStatus & S370UnitStatus.DeviceEnd) == 0; i++)
            {
                _now += 1000;
                _device.Clock(new SchedulerTick(_now, 0));
            }

            ending |= _device.PendingStatus;
            _device.ClearPendingStatus();
            return ending;
        }
    }
}
