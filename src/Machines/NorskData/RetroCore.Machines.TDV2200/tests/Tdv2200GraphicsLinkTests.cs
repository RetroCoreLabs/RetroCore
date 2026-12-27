//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base;
using RetroCore.Chips.TexasInstruments;
using RetroCore.Machines.TdvFamily;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The two boards joined: everything goes through the host line only, both firmwares unpatched.
    /// </summary>
    /// <remarks>
    /// Runs on the two assumptions of <see cref="TDV2200Machine"/> (NMI from the frame tick, the Z80
    /// at <see cref="TDV2200Machine.Td720AssumedCpuHz"/>).
    /// </remarks>
    [TestFixture]
    public class Tdv2200GraphicsLinkTests
    {
        private const int BootInstructions = 21_000_000;

        /// <summary>
        /// The folder of the recorded NOTIS-BG sessions under <c>TestData</c> in the data folder
        /// (<c>&lt;data folder&gt;/TestData/NotisBg</c>).
        /// </summary>
        /// <remarks>
        /// The recordings (<c>bg-*.hex.txt</c>) are RetroTerm byte logs of what Norsk Data's
        /// NOTIS-BG sent to its terminal: NOTIS-BG C04 byte logs (NDInsight
        /// Installation/Software/ND-210793/captures/2026-12-05), and one of NOTIS-BG B04 recorded
        /// 2026-12-14. What NOTIS-BG sent is Norsk Data's output, so the files are not kept in the
        /// source code. A test that needs one fails, naming the folder and the file, when it is
        /// not installed.
        /// </remarks>
        private const string NotisBgArea = "NotisBg";

        /// <summary>
        /// The folder the replay test writes the host bytes of each chart to (<c>name.bin</c>):
        /// <c>retrocore-notis-bg</c> in the system's temporary folder. Those bytes are NOTIS-BG's
        /// own output, so they are not written into the source tree, where they were kept before.
        /// </summary>
        private static readonly string s_hostBytesFolder = Path.Combine(Path.GetTempPath(), "retrocore-notis-bg");

        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.GraphicsLinkTests", Guid.NewGuid().ToString("N"));

        private readonly StringBuilder _received = new StringBuilder();

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            if (Directory.Exists(s_nvramScratch))
            {
                Directory.Delete(s_nvramScratch, true);
            }
        }

        [Test]
        public void GraphicsFitted_SetsTheSetupByte_AndBothBoardsStart()
        {
            TDV2200Machine machine = BootedOnline(out _);
            Assert.That(machine.Earom.ReadPackedByte(0x0B), Is.EqualTo((byte)'G'), "set-up byte 0Bh");
            Assert.That(machine.MemoryMap.PeekByte(0x5953), Is.EqualTo((byte)'G'), "the main board read it at 21CB");
            Assert.That(machine.GraphicsBoard.DisplayChip.HorizontalDisplayed, Is.EqualTo(0x18), "the board has set up its display chip");
            Assert.That(machine.GraphicsBoard.Memory.UnmappedAccesses, Is.EqualTo(0));
            Assert.That(machine.GraphicsBoard.Ports.UnmappedAccesses, Is.EqualTo(0));
            Assert.That(machine.GetDebuggableCpus().Count, Is.EqualTo(2), "8085 and Z80 for the debugger");
        }

        [Test]
        public void IdentifyRequestFromTheHost_IsAnsweredByTheGraphicsBoard()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            _received.Clear();
            line.OnByteOutput += OnHostByte;
            byte[] request = { 0x1F, 0x1B, 0x22, 0x31, 0x37, 0x68 };
            for (int i = 0; i < request.Length; i++)
            {
                Assert.That(line.TryWriteByte(request[i]), Is.True);
                machine.Run(50_000);
            }
            machine.Run(3_000_000);
            string text = _received.ToString();
            TestContext.Out.WriteLine("host received: " + text);
            Assert.That(text, Does.Contain("TD720 FW067 V1.4 (C) Copyright Digital Engineering, Inc. 1984"));
        }

        /// <summary>
        /// ESC FF in graphics mode erases the board's picture, and the board then sends code 84h to
        /// the main board (U61 02DB, 0EF4), whose handler (U32 9754, through the AND 7 table at
        /// 9729) homes the cursor (124B) and erases the text screen (153E).
        /// </summary>
        [Test]
        public void EscFfInGraphicsMode_ErasesTheTextScreenToo()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            // On a new line: the board's start-up banner is on row 0 (86h + character pairs).
            Send(machine, line, Encoding.ASCII.GetBytes("\r\nFORM TEXT ON THE SCREEN"));
            machine.Run(500_000);
            string before = Screen(machine);
            TestContext.Out.WriteLine("before:\n" + before);
            Assert.That(before, Does.Contain("FORM TEXT ON THE SCREEN"), "precondition: the text is shown");

            Send(machine, line, new byte[] { 0x1F, 0x1B, 0x0C });
            machine.Run(3_000_000);
            string after = Screen(machine);
            TestContext.Out.WriteLine("after:\n" + after);
            Assert.That(after, Does.Not.Contain("FORM TEXT"), "the text screen is erased");
        }

        /// <summary>
        /// Measurements for the ndterm session's questions (E:\Dev\HW\Tandberg questions file, 2026-12-10)
        /// with the real firmwares: where the text cursor is after graphics mode, what text sent
        /// in graphics mode does to the text screen, and what ESC [ ? 38 h does. Factory set-up
        /// (Extended Control off). Measured 2026-12-10: the cursor stays where it was before US,
        /// text between US and CAN is drawn by the board and not on the text screen, and
        /// ESC [ ? 38 h and ESC ETX show nothing.
        /// </summary>
        /// <param name="name">
        /// Case name for the output.
        /// </param>
        /// <param name="hex">
        /// Host bytes sent after "\r\nAB" and a cursor at row 1, column 2, as hex pairs.
        /// </param>
        /// <param name="row1">
        /// The text expected on row 1 afterwards.
        /// </param>
        /// <param name="column">
        /// The text cursor column expected afterwards (row 1).
        /// </param>
        /// <param name="drawn">
        /// True when the graphics picture must have dots lit.
        /// </param>
        [TestCase("US vector CAN", "1F1D2C70204020702C703F481F18", "AB", 2, true)]
        [TestCase("US vector CAN text", "1F1D2C70204020702C703F481F18585958", "ABXYX", 5, true)]
        [TestCase("US text CR LF BEL CAN", "1F4142430D0A07444518", "AB", 2, true)]
        [TestCase("US text CAN only", "1F41424318", "AB", 2, true)]
        [TestCase("ESC [ ? 38 h then text", "1B5B3F3338685859", "ABXY", 4, false)]
        [TestCase("ESC [ ? 38 h ESC ETX then text", "1B5B3F333868585A1B035859", "ABXZXY", 6, false)]
        public void TextSideOfGraphicsMode_CursorTextAndPicture(string name, string hex, string row1, int column, bool drawn)
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            Send(machine, line, Encoding.ASCII.GetBytes("\r\nAB"));
            machine.Run(500_000);
            string startCursor = "row " + machine.Vtc.CursorRowAddress + " col " + machine.Vtc.CursorCharacterAddress;
            byte[] bytes = Convert.FromHexString(hex);
            Send(machine, line, bytes);
            machine.Run(5_000_000);
            int lit = 0;
            ReadOnlySpan<byte> picture = machine.GraphicsBoard.Memory.Picture;
            for (int i = 0; i < picture.Length; i++)
            {
                for (int bit = 0; bit < 8; bit++)
                {
                    lit += (picture[i] >> bit) & 1;
                }
            }
            TestContext.Out.WriteLine(name + ": cursor before " + startCursor + ", after row "
                + machine.Vtc.CursorRowAddress + " col " + machine.Vtc.CursorCharacterAddress
                + ", graphics dots lit " + lit + ", first displayed RAM row " + machine.Vtc.FirstDisplayedRow);
            TestContext.Out.WriteLine(Screen(machine));
            Assert.That(machine.Display.GetRowText(1).TrimEnd('.', ' '), Is.EqualTo(row1), name + ": row 1");
            Assert.That(machine.Vtc.CursorRowAddress, Is.EqualTo(1), name + ": cursor row");
            Assert.That(machine.Vtc.CursorCharacterAddress, Is.EqualTo(column), name + ": cursor column");
            Assert.That(lit > 0, Is.EqualTo(drawn), name + ": graphics dots lit " + lit);
        }

        /// <summary>
        /// The picture the hosts show: text from the host and a Tektronix vector, both on screen
        /// (overlaid). Saves the frame to the package's screenshots folder.
        /// </summary>
        [Test]
        public void TextAndAVector_AreBothOnTheCombinedPicture()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            Send(machine, line, new byte[] { 0x1F, 0x1B, 0x0C });
            machine.Run(3_000_000);
            // A vector across, then back to text with US CAN and a label.
            Send(machine, line, new byte[] { 0x1F, 0x1D, 0x2C, 0x70, 0x20, 0x40, 0x2C, 0x70, 0x3F, 0x48, 0x1F, 0x18 });
            machine.Run(3_000_000);
            Send(machine, line, Encoding.ASCII.GetBytes("LABEL"));
            machine.Run(1_000_000);

            IDisplayChip screen = ((IGraphicsMachine)machine).Display;
            Assert.That(screen, Is.SameAs(machine.CombinedDisplay));
            uint[] frame = screen.GetDisplayBuffer()!;
            int width = Tdv2200CombinedDisplay.PixelWidth;
            int height = Tdv2200CombinedDisplay.PixelHeight;
            string folder = Path.Combine(PackageFolder(), "screenshots");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "tdv2200-text-and-vector.png");
            RetroCore.Desktop.Tests.ScreenPng.Write(path, frame, width, height);
            TestContext.Out.WriteLine("frame: " + path);
            TestContext.Out.WriteLine(Screen(machine));

            // The vector is dot line 163 (Y 400), dots 0-703 (board test); the cursor may flip its end.
            int onLine = 0;
            for (int x = 0; x < width; x++)
            {
                if (frame[(163 * width) + x] == TdvDisplay.ForegroundColour)
                {
                    onLine++;
                }
            }
            StringBuilder runs = new StringBuilder();
            int runStart = -1;
            for (int x = 0; x <= width; x++)
            {
                bool on = x < width && frame[(163 * width) + x] == TdvDisplay.ForegroundColour;
                if (on && runStart < 0)
                {
                    runStart = x;
                }
                else if (!on && runStart >= 0)
                {
                    runs.Append(runStart).Append("..").Append(x - 1).Append(' ');
                    runStart = -1;
                }
            }
            TestContext.Out.WriteLine("lit on line 163: " + onLine + ", runs " + runs);
            // Dots 0-703 (the board test's scale) at the third timing set's offset; nothing else lit.
            Assert.That(runs.ToString(), Is.EqualTo("0..703 "), "the vector is on the picture");
            Assert.That(machine.CombinedDisplay.GraphicsColumnOffset, Is.EqualTo(0x13), "R2 18h pairs with 13h");
            Assert.That(Screen(machine), Does.Contain("LABEL"), "the text is still in the text screen");
            int textLit = 0;
            for (int y = 0; y < 28; y++)
            {
                for (int x = 0; x < 80; x++)
                {
                    if (frame[(y * width) + x] != TdvDisplay.BackgroundColour)
                    {
                        textLit++;
                    }
                }
            }
            TestContext.Out.WriteLine("lit in the top-left text area: " + textLit);
        }

        /// <summary>
        /// Text on the screen before NOTIS-BG starts must not show through behind its chart. Seen
        /// live 2026-12-10 on a D102 copy: the login lines and the terminal-type list were drawn on
        /// top of the line chart while the screen RAM (machine.screen.text) was empty. Fills the
        /// screen with text, replays the recorded EX05/EX06 session, then checks that every text row
        /// the picture shows lit is a row the screen RAM holds text in.
        /// </summary>
        [Test]
        [Explicit("Minutes of machine time: about 18 KB at 9600 baud through both firmwares.")]
        public void NotisBgLineChart_AfterOldText_PictureShowsOnlyTheScreenRam()
        {
            byte[] host = HostBytesUntil(RetroCore.Testing.TestDataFiles.Require(NotisBgArea, "bg-ex05-ex06.hex.txt"),
                "[20:15:17.102]");
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            for (int n = 0; n < 30; n++)
            {
                byte[] old = Encoding.ASCII.GetBytes("OLD TEXT LINE " + n + "\r\n");
                for (int i = 0; i < old.Length; i++)
                {
                    Assert.That(line.TryWriteByte(old[i]), Is.True);
                    machine.Run(2560);
                }
            }
            for (int i = 0; i < host.Length; i++)
            {
                Assert.That(line.TryWriteByte(host[i]), Is.True);
                machine.Run(2560);
            }
            machine.Run(20_000_000);

            Tms9927 vtc = machine.Vtc;
            string state = "VTC valid " + vtc.IsConfigurationValid + ", timing chain held " + vtc.TimingChainHeld
                + ", rows " + vtc.DataRowsPerFrame + ", last row " + vtc.LastDisplayedDataRow
                + ", scans " + vtc.ScansPerDataRow + ", first row " + vtc.FirstDisplayedRow
                + ", chars " + vtc.CharactersPerDataRow + "/" + vtc.HorizontalCharacterCount
                + ", scan lines " + vtc.ScanLinesPerFrame;
            IScreenTextMachine reader = machine;
            string[] rows = reader.ReadScreenText();
            uint[] text = machine.Display.GetDisplayBuffer()!;
            int scans = Math.Max(1, vtc.ScansPerDataRow);
            string problems = "";
            for (int r = 0; r < rows.Length && (r + 1) * scans <= TdvDisplay.PixelHeight; r++)
            {
                if (rows[r].Trim('.', ' ').Length != 0)
                {
                    continue;
                }
                int lit = 0;
                for (int y = r * scans; y < (r + 1) * scans; y++)
                {
                    for (int x = 0; x < TdvDisplay.PixelWidth; x++)
                    {
                        if (text[(y * TdvDisplay.PixelWidth) + x] != TdvDisplay.BackgroundColour)
                        {
                            lit++;
                        }
                    }
                }
                // A cursor lights at most one cell.
                if (lit > TdvDisplay.CellWidth * scans)
                {
                    problems += "row " + r + ": " + lit + " dots lit, screen RAM empty; ";
                }
            }
            TestContext.Out.WriteLine(state);
            TestContext.Out.WriteLine(string.Join(Environment.NewLine, rows));
            Assert.That(problems, Is.Empty, state);
        }

        /// <summary>
        /// Replays what a real NOTIS-BG C04 sent to its terminal for the line chart of examples 5
        /// and 6 (byte log of 2026-12-05, RetroTerm as the terminal), host side only, paced at 9600
        /// baud, up to the key that ended the chart. The emulated terminal makes its own replies.
        /// Saves the frame for a side-by-side look with the log's own PNG.
        /// </summary>
        [Test]
        [Explicit("Minutes of machine time: about 18 KB at 9600 baud through both firmwares.")]
        public void NotisBgLineChart_Replayed_DrawsTheChart()
        {
            byte[] host = HostBytesUntil(RetroCore.Testing.TestDataFiles.Require(NotisBgArea, "bg-ex05-ex06.hex.txt"),
                "[20:15:17.102]");
            TestContext.Out.WriteLine("host bytes replayed: " + host.Length);
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            // 10 bits a byte at 9600 baud on the 2,457,600 Hz 8085 clock: 2560 cycles.
            for (int i = 0; i < host.Length; i++)
            {
                Assert.That(line.TryWriteByte(host[i]), Is.True);
                machine.Run(2560);
            }
            machine.Run(20_000_000);

            uint[] frame = machine.CombinedDisplay.GetDisplayBuffer()!;
            int width = Tdv2200CombinedDisplay.PixelWidth;
            string folder = Path.Combine(PackageFolder(), "screenshots");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "tdv2200-notis-bg-line-chart.png");
            RetroCore.Desktop.Tests.ScreenPng.Write(path, frame, width, Tdv2200CombinedDisplay.PixelHeight);
            TestContext.Out.WriteLine("frame: " + path);
            TestContext.Out.WriteLine(Screen(machine));
            int graphicsLit = 0;
            ReadOnlySpan<byte> picture = machine.GraphicsBoard.Memory.Picture;
            for (int i = 0; i < picture.Length; i++)
            {
                for (int bit = 0; bit < 8; bit++)
                {
                    graphicsLit += (picture[i] >> bit) & 1;
                }
            }
            TestContext.Out.WriteLine("graphics dots lit: " + graphicsLit);
            Assert.That(graphicsLit, Is.GreaterThan(1000), "the chart is drawn in the graphics picture");
        }

        /// <summary>
        /// The three NOTIS-BG example charts (EX01/02 bar chart, EX03/04 pie chart, EX05/06 line
        /// chart), recorded on D102 on 2026-12-05, replayed through both firmwares. Each stream ends
        /// at the operator's first CR after the chart was drawn. Writes, per chart, the combined
        /// picture (name.png) to screenshots/notis-bg and the host bytes (name.bin) to
        /// <see cref="s_hostBytesFolder"/>, as reference data for other TDV 2200 graphics
        /// implementations. The host bytes are NOTIS-BG's own output and are not kept in the
        /// source tree.
        /// </summary>
        /// <param name="log">
        /// The capture file in the data folder (<see cref="NotisBgArea"/>).
        /// </param>
        /// <param name="stopAt">
        /// Time stamp of the first line not replayed.
        /// </param>
        /// <param name="name">
        /// The output file name, without extension.
        /// </param>
        [TestCase("bg-ex01-ex02-gifrun.hex.txt", "[20:16:46.633]", "notis-bg-ex01-ex02")]
        [TestCase("bg-ex03-ex04-gifrun.hex.txt", "[20:20:33.024]", "notis-bg-ex03-ex04")]
        [TestCase("bg-ex05-ex06-gifrun.hex.txt", "[20:21:21.566]", "notis-bg-ex05-ex06")]
        // NOTIS-BG B04 (10758B, 32-bit floats) line chart BG-EX04, recorded 2026-12-14. It sends
        // 7Fh as a coordinate byte (low Y = 31), which the older recordings were not chosen for.
        [TestCase("bg-ex04-b04-32bit.hex.txt", "[none]", "notis-bg-b04-ex04")]
        [Explicit("Minutes of machine time per chart through both firmwares; writes reference files.")]
        public void NotisBgExampleChart_Replayed_WritesStreamAndPicture(string log, string stopAt, string name)
        {
            byte[] host = HostBytesUntil(RetroCore.Testing.TestDataFiles.Require(NotisBgArea, log), stopAt);
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            for (int i = 0; i < host.Length; i++)
            {
                Assert.That(line.TryWriteByte(host[i]), Is.True);
                machine.Run(2560);
            }
            machine.Run(20_000_000);

            string folder = Path.Combine(PackageFolder(), "screenshots", "notis-bg");
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(s_hostBytesFolder);
            string bin = Path.Combine(s_hostBytesFolder, name + ".bin");
            File.WriteAllBytes(bin, host);
            TestContext.Out.WriteLine(name + ": host bytes written to " + bin);
            string png = Path.Combine(folder, name + ".png");
            RetroCore.Desktop.Tests.ScreenPng.Write(png, machine.CombinedDisplay.GetDisplayBuffer()!,
                Tdv2200CombinedDisplay.PixelWidth, Tdv2200CombinedDisplay.PixelHeight);
            int graphicsLit = 0;
            ReadOnlySpan<byte> picture = machine.GraphicsBoard.Memory.Picture;
            for (int i = 0; i < picture.Length; i++)
            {
                for (int bit = 0; bit < 8; bit++)
                {
                    graphicsLit += (picture[i] >> bit) & 1;
                }
            }
            TestContext.Out.WriteLine(name + ": " + host.Length + " host bytes, " + graphicsLit + " graphics dots, " + png);
            Assert.That(graphicsLit, Is.GreaterThan(1000), "the chart is drawn in the graphics picture");
        }

        /// <summary>
        /// The light pen from a click: with scaling off (ESC "5;1h) and the pen chosen as the
        /// cross-hair device (ESC "1q) the host asks for the cross-hair (ESC SUB), a click lands on dot (200, line 100 from the top), and the
        /// graphics board's own firmware reports that dot to the host (X 200, Y 335 - 100 = 235).
        /// </summary>
        [TestCase(200, 100)]
        [TestCase(37, 300)]
        [TestCase(650, 12)]
        public void ClickWithTheLightPen_IsReportedByTheFirmwareAsTheClickedDot(int x, int line)
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole hostLine);
            // ESC "1q selects the pen for ESC SUB (U61 0394 sets F0A9; 02E4 then takes 1EB1).
            Send(machine, hostLine, new byte[] { 0x1F, 0x1B, 0x22, 0x35, 0x3B, 0x31, 0x68, 0x1B, 0x22, 0x31, 0x71, 0x1B, 0x1A });
            machine.Run(2_000_000);
            List<byte> got = new List<byte>();
            hostLine.OnByteOutput += got.Add;
            Assert.That(machine.MovePointerAbsolute(x, line, true, false), Is.True);
            machine.Run(6_000_000);
            machine.MovePointerAbsolute(x, line, false, false);
            machine.Run(1_000_000);
            StringBuilder hex = new StringBuilder();
            for (int i = 0; i < got.Count; i++)
            {
                hex.Append(got[i].ToString("X2")).Append(' ');
            }
            TestContext.Out.WriteLine("host received: " + hex);
            // The report: a character, then X high/low and Y high/low (5 bits each), then CR.
            int cr = got.LastIndexOf(0x0D);
            Assert.That(cr, Is.GreaterThanOrEqualTo(5), "a report ending in CR");
            int rx = ((got[cr - 4] & 0x1F) << 5) | (got[cr - 3] & 0x1F);
            int ry = ((got[cr - 2] & 0x1F) << 5) | (got[cr - 1] & 0x1F);
            TestContext.Out.WriteLine("reported " + rx + ", " + ry);
            // The pen resolves 2 dots across (16 positions in a 32-dot character, table 0DD3).
            Assert.That(rx, Is.EqualTo(x).Within(1), "X within the firmware's resolution");
            Assert.That(ry, Is.EqualTo(335 - line));
        }

        /// <summary>
        /// The light pen with scaling ON (ESC "5;0h, Tektronix units; the scaling-off case is the test
        /// above): a click is reported, the report is sent back as a point, and the point must light the
        /// dot that was clicked. NOTIS-BG itself sends ESC "5;1h (scaling off) before a chart and
        /// ESC "5;0h after it (every bg-*.hex.txt capture; they are in the data folder, TestData/NotisBg). Written 2026-12-10 when lines
        /// between clicks landed in the wrong place; that was in RetroTerm's Tektronix replies, not here.
        /// </summary>
        [TestCase(200, 100)]
        [TestCase(37, 300)]
        [TestCase(650, 12)]
        public void ClickWithScalingOn_ThePointDrawnFromTheReport_IsTheClickedDot(int x, int line)
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole hostLine);
            Send(machine, hostLine, new byte[] { 0x1F, 0x1B, 0x22, 0x35, 0x3B, 0x30, 0x68, 0x1B, 0x22, 0x31, 0x71, 0x1B, 0x1A });
            machine.Run(2_000_000);
            List<byte> got = new List<byte>();
            hostLine.OnByteOutput += got.Add;
            Assert.That(machine.MovePointerAbsolute(x, line, true, false), Is.True);
            machine.Run(6_000_000);
            machine.MovePointerAbsolute(x, line, false, false);
            machine.Run(1_000_000);
            int cr = got.LastIndexOf(0x0D);
            Assert.That(cr, Is.GreaterThanOrEqualTo(5), "a report ending in CR");
            byte[] report = { got[cr - 4], got[cr - 3], got[cr - 2], got[cr - 1] };
            int rx = ((report[0] & 0x1F) << 5) | (report[1] & 0x1F);
            int ry = ((report[2] & 0x1F) << 5) | (report[3] & 0x1F);

            // Clear the picture (ESC FF), then a point at the reported address: GS, Y high, Y low, X high, X low twice.
            Send(machine, hostLine, new byte[] { 0x1B, 0x0C });
            machine.Run(4_000_000);
            byte hy = (byte)(0x20 | (ry >> 5)), ly = (byte)(0x60 | (ry & 0x1F)), hx = (byte)(0x20 | (rx >> 5)), lx = (byte)(0x40 | (rx & 0x1F));
            Send(machine, hostLine, new byte[] { 0x1D, hy, ly, hx, lx, hy, ly, hx, lx, 0x1F });
            machine.Run(4_000_000);
            // The window shows picture column (dot + GraphicsColumnOffset), so the dot drawn is column - offset.
            int offset = machine.CombinedDisplay.GraphicsColumnOffset;
            ReadOnlySpan<byte> picture = machine.GraphicsBoard.Memory.Picture;
            int litCount = 0, litX = -1, litLine = -1;
            for (int bank = 0; bank < Td720Memory.BankCount; bank++)
            {
                for (int i = 0; i < Td720Memory.BankSize; i++)
                {
                    byte b = picture[(bank * Td720Memory.BankSize) + i];
                    for (int bit = 0; bit < 8 && b != 0; bit++)
                    {
                        if (((b >> (7 - bit)) & 1) != 0)
                        {
                            litCount++;
                            litX = ((i % 96) * 8) + bit - offset;
                            litLine = ((i / 96) * 4) + bank;
                        }
                    }
                }
            }
            TestContext.Out.WriteLine("clicked " + x + "," + line + "; reported " + rx + "," + ry + " (Tektronix units); drawn at " + litX + "," + litLine);
            Assert.That(litCount, Is.EqualTo(1), "one dot for the point");
            // The pen resolves 2 dots across (16 positions in a 32-dot character, table 0DD3).
            Assert.That(litX, Is.EqualTo(x).Within(1));
            Assert.That(litLine, Is.EqualTo(line));
        }

        /// <summary>
        /// Speed: the NOTIS-BG line chart replay, timed. Prints machine time (8085 cycles over its
        /// 2,457,600 Hz clock) against wall time; above 1.0 the machine runs faster than a real
        /// terminal.
        /// </summary>
        [Test]
        [Explicit("Timing measurement; run in Release.")]
        public void NotisBgLineChart_Replayed_Speed()
        {
            byte[] host = HostBytesUntil(RetroCore.Testing.TestDataFiles.Require(NotisBgArea, "bg-ex05-ex06.hex.txt"),
                "[20:15:17.102]");
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            long startCycles = machine.Cpu.TotalCycles;
            System.Diagnostics.Stopwatch wall = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < host.Length; i++)
            {
                Assert.That(line.TryWriteByte(host[i]), Is.True);
                // Time for one byte in instructions of 4-10 cycles (one byte at 9600 baud is 3840 cycles).
                machine.Run(400);
            }
            wall.Stop();
            long machineCycles = machine.Cpu.TotalCycles - startCycles;
            Assert.That(machineCycles, Is.GreaterThan(0), "the 8085 counts its cycles");
            double machineSeconds = machineCycles / machine.CurrentCpuHz;
            TestContext.Out.WriteLine("bytes " + host.Length + ", machine " + machineSeconds.ToString("F2") + " s, wall "
                + wall.Elapsed.TotalSeconds.ToString("F2") + " s, speed " + (machineSeconds / wall.Elapsed.TotalSeconds).ToString("F2") + "x real time");

            // The picture the hosts fetch once a frame: text rendered, graphics overlaid.
            machine.CombinedDisplay.GetDisplayBuffer();
            System.Diagnostics.Stopwatch render = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 500; i++)
            {
                machine.CombinedDisplay.GetDisplayBuffer();
            }
            render.Stop();
            double perFrameMs = render.Elapsed.TotalMilliseconds / 500;
            TestContext.Out.WriteLine("one combined frame: " + perFrameMs.ToString("F3") + " ms (50 frames a second = "
                + (perFrameMs * 50 / 10).ToString("F1") + " % of one core)");
        }

        [Test]
        public void GraphicsNone_ClearsTheSetupByte_AndTheBoardStaysStill()
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.NvramDirectoryOverride = s_nvramScratch;
            machine.Cpu.ClockSpeed = 0;
            machine.ProgramFactorySetupMemory();
            machine.ConfigureFromArgs(new[] { "--graphics=none" });
            machine.Reset();
            machine.Run(6_000_000);
            Assert.That(machine.Earom.ReadPackedByte(0x0B), Is.Not.EqualTo((byte)'G'));
            Assert.That(machine.GraphicsBoard.Cpu.Registers.PC, Is.EqualTo(0), "the board's Z80 never ran");
        }

        private static void Send(TDV2200Machine machine, IMachineConsole line, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                Assert.That(line.TryWriteByte(bytes[i]), Is.True);
                machine.Run(50_000);
            }
        }

        // The host-to-terminal bytes (lines marked <<<) of a RetroTerm hex log, up to the line that
        // starts with the given time stamp.
        /// <summary>
        /// The NOTIS-BG EX01/EX02 chart at a true 19200 baud draws exactly the picture the slow
        /// replay draws, once the terminal is told to use XON/XOFF.
        /// </summary>
        /// <remarks>
        /// The host here behaves like a real one: one byte every 19200-baud character time of real
        /// time, and nothing while the terminal's last flow-control byte was XOFF. Communication
        /// Handshake is set to XON/XOFF through the terminal's own set-up menu. At factor 1 the
        /// 8085, then emulated at 2.4576 MHz (too slow, see Tdv2200CpuHz), could not keep its
        /// 256-byte input buffer from filling while it drew, and bytes were dropped (measured 2026-12-06: 2,326 dropped). The test compares the graphics
        /// board's whole picture memory with a replay slow enough that nothing is dropped. Measured
        /// the same day with this test: factor 1 leaves 6,283 picture bytes different, factor 2
        /// leaves 3,620, factor 4 draws exactly the slow replay's picture. Since the host-line queue
        /// obeys the terminal's XOFF too (bytes already sent wait in the emulator instead of
        /// overflowing the terminal), every factor draws the exact picture, even with a host that
        /// ignores XOFF.
        /// </remarks>
        /// <param name="factor">
        /// The CPU speed factor.
        /// </param>
        /// <param name="hostObeysXoff">
        /// Whether the test's host stops sending on XOFF. When it does not, the bytes wait in the
        /// terminal's host-line queue, which obeys the terminal's XOFF itself.
        /// </param>
        [TestCase(1, true)]
        [TestCase(1, false)]
        [TestCase(4, true)]
        [TestCase(8, true)]
        [Explicit("Two full chart replays through both firmwares.")]
        public void NotisBgChartAt19200Baud_WithXonXoff_DrawsTheSamePicture(int factor, bool hostObeysXoff)
        {
            byte[] host = HostBytesUntil(RetroCore.Testing.TestDataFiles.Require(NotisBgArea, "bg-ex01-ex02-gifrun.hex.txt"), "[20:16:46.633]");

            TDV2200Machine slow = BootedOnline(out IMachineConsole slowLine);
            for (int i = 0; i < host.Length; i++)
            {
                Assert.That(slowLine.TryWriteByte(host[i]), Is.True);
                slow.Run(2560);
            }
            slow.Run(20_000_000);
            byte[] expected = slow.GraphicsBoard.Memory.Picture.ToArray();

            TDV2200Machine fast = BootedOnline(out IMachineConsole fastLine, factor);
            ChooseXonXoff(fast);
            bool stopped = false;
            fastLine.OnByteOutput += value =>
            {
                if (value == 0x13)
                {
                    stopped = true;
                }
                else if (value == 0x11)
                {
                    stopped = false;
                }
            };
            // 10 bits per character at 19200 baud, in 8085 cycles at this factor.
            long cyclesPerByte = (long)(fast.CurrentCpuHz * 10 / 19200);
            long due = fast.Cpu.TotalCycles;
            for (int i = 0; i < host.Length; i++)
            {
                while (stopped && hostObeysXoff)
                {
                    fast.Run(16);
                    due = fast.Cpu.TotalCycles;
                }
                due += cyclesPerByte;
                while (!fastLine.TryWriteByte(host[i]))
                {
                    fast.Run(16);
                }
                while (fast.Cpu.TotalCycles < due)
                {
                    fast.Run(16);
                }
            }
            fast.Run(20_000_000 * factor);

            string png = Path.Combine(PackageFolder(), "screenshots", "notis-bg", "ex01-ex02-19200-x" + factor + (hostObeysXoff ? "" : "-host-ignores-xoff") + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(png)!);
            RetroCore.Desktop.Tests.ScreenPng.Write(png, fast.CombinedDisplay.GetDisplayBuffer()!,
                Tdv2200CombinedDisplay.PixelWidth, Tdv2200CombinedDisplay.PixelHeight);
            TestContext.Out.WriteLine("frame " + png);
            byte[] actual = fast.GraphicsBoard.Memory.Picture.ToArray();
            int differing = 0;
            for (int i = 0; i < expected.Length; i++)
            {
                if (expected[i] != actual[i])
                {
                    differing++;
                }
            }
            Assert.That(differing, Is.EqualTo(0), "picture memory bytes that differ from the slow replay");
        }

        private static byte[] HostBytesUntil(string logPath, string stopAt)
        {
            string[] lines = File.ReadAllLines(logPath);
            List<byte> bytes = new List<byte>();
            for (int i = 0; i < lines.Length; i++)
            {
                string l = lines[i];
                if (l.StartsWith(stopAt, StringComparison.Ordinal))
                {
                    break;
                }
                int mark = l.IndexOf("<<< ", StringComparison.Ordinal);
                if (mark < 0)
                {
                    continue;
                }
                int bar = l.IndexOf('|', mark);
                string hex = (bar < 0 ? l.Substring(mark + 4) : l.Substring(mark + 4, bar - mark - 4)).Trim();
                string[] parts = hex.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                for (int k = 0; k < parts.Length; k++)
                {
                    bytes.Add(Convert.ToByte(parts[k], 16));
                }
            }
            Assert.That(bytes.Count, Is.GreaterThan(0), "no host bytes in " + logPath);
            return bytes.ToArray();
        }

        // This file is src/Machines/NorskData/RetroCore.Machines.TDV2200/tests/Tdv2200GraphicsLinkTests.cs.
        private static string PackageFolder([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
            => Path.GetDirectoryName(Path.GetDirectoryName(sourceFile)!)!;

        private static string Screen(TDV2200Machine machine)
        {
            StringBuilder screen = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                screen.Append(machine.Display.GetRowText(row).TrimEnd('.')).Append('\n');
            }
            return screen.ToString();
        }

        private void OnHostByte(byte value)
        {
            if (value >= 0x20 && value < 0x7F)
            {
                _received.Append((char)value);
            }
        }

        /// <summary>
        /// Sets Communication Handshake to XON/XOFF through the set-up menu, as a user does: MODE
        /// twice, Communication Switches, down to the handshake row, one step right of Off.
        /// </summary>
        /// <param name="machine">
        /// A booted terminal showing no set-up menu.
        /// </param>
        private static void ChooseXonXoff(TDV2200Machine machine)
        {
            Press(machine, HostKey.F11, true, 300_000);
            Press(machine, HostKey.F11, true, 6_000_000);
            Press(machine, HostKey.Down, false, 1_000_000);
            Press(machine, HostKey.Down, false, 1_000_000);
            Press(machine, HostKey.NumPadEnter, false, 6_000_000);
            for (int i = 0; i < 4; i++)
            {
                Press(machine, HostKey.Down, false, 600_000);
            }
            Press(machine, HostKey.NumPadEnter, false, 3_000_000);
            Press(machine, HostKey.Right, false, 1_000_000);
            Press(machine, HostKey.NumPadEnter, false, 3_000_000);
            Assert.That(machine.Display.GetRowText(6), Does.Contain("XON/XOFF"), "the handshake row after the choice");
            Press(machine, HostKey.Escape, false, 3_000_000);
            Press(machine, HostKey.Escape, false, 3_000_000);
            Press(machine, HostKey.Escape, false, 20_000_000);
        }

        private static void Press(TDV2200Machine machine, HostKey key, bool withCtrl, int runAfter)
        {
            if (withCtrl)
            {
                machine.KeyDown(HostKey.LeftCtrl);
            }
            machine.KeyDown(key);
            machine.Run(100_000);
            machine.KeyUp(key);
            if (withCtrl)
            {
                machine.KeyUp(HostKey.LeftCtrl);
            }
            machine.Run(runAfter);
        }

        private static TDV2200Machine BootedOnline(out IMachineConsole line)
        {
            return BootedOnline(out line, 1);
        }

        private static TDV2200Machine BootedOnline(out IMachineConsole line, int cpuSpeedFactor)
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.CpuSpeedFactor = cpuSpeedFactor;
            machine.NvramDirectoryOverride = s_nvramScratch;
            machine.Cpu.ClockSpeed = 0;
            machine.ProgramFactorySetupMemory();
            machine.Earom.ProgramPackedByte(3, 0x21);
            line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            Assert.That(machine.CharacterDevices.Attach(line.Name, new FakeTransport(), "fake"), Is.True);
            machine.Reset();
            machine.Run(BootInstructions);
            return machine;
        }

        private sealed class FakeTransport : IConsoleTransport
        {
            public ConsoleTransportState State { get; set; } = ConsoleTransportState.Open;

            public string Name => "fake";

            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }

            public void Attach(IMachineConsole console)
            {
            }

            public void Detach()
            {
                State = ConsoleTransportState.Closed;
            }
        }
    }
}
