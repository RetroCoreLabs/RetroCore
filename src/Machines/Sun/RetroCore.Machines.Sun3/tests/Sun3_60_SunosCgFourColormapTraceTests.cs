//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Records what SunOS 4.1.1 writes to the CG4 Bt458 and P4 register while it boots on a
    /// Sun-3/60 with only a CG4: which byte lanes of each Bt458 port it writes (a 32-bit
    /// write reaches the bus as four byte writes), and every value written to the P4 register,
    /// whose bit 1 enables the card's vertical retrace interrupt.
    /// </summary>
    /// <remarks>
    /// Diagnostic: the report is written to <c>Sun3_SunOS_CgFour_bt458_trace.txt</c> next to
    /// the test binary.
    /// </remarks>
    [TestFixture]
    [Category("SunOS")]
    public sealed class Sun3_60_SunosCgFourColormapTraceTests
    {
        /// <summary>SunOS 4.1.1 working-copy image path. Gitignored; absent on CI.</summary>
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        /// <summary>Bt458 base on OBMEM (Sun3Machine.Sun3_Cg4b_Cmap).</summary>
        private const uint BtBase = 0xFF20_0000;

        /// <summary>End of the Bt458 window, exclusive.</summary>
        private const uint BtEnd = BtBase + 0x2000;

        /// <summary>P4 register on OBMEM.</summary>
        private const uint P4Base = 0xFF30_0000;

        /// <summary>Instruction budget, the same as the boot-to-login tests.</summary>
        private const long MaxInstructions = 4_000_000_000L;

        /// <summary>
        /// Boot SunOS on the CG4 and report the Bt458 and P4 register writes.
        /// </summary>
        [Test]
        [Explicit("Needs the 1 GiB SunOS image and several minutes of CPU time.")]
        public void Sun3_60_SunOS411_CgFour_Bt458AndP4Writes()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgfour" });
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            machine.Reset();

            // Writes per byte offset inside the 16-byte Bt458 port block: 0..3 address,
            // 4..7 palette, 8..B control, C..F overlay colours.
            long[] btLane = new long[16];
            long retiredNow = 0;
            long firstLaneOtherThanLow = -1;
            StringBuilder p4 = new StringBuilder();
            int p4Count = 0;

            MemoryMapper obmem = ((SystemBus.SystemBus)machine.M68K.State.PhysicalBus!).GetSpaceMapper(Sun3Machine.SpaceObmem);
            obmem.DebuggingEnabled = true;
            obmem.MemoryAccessed += (address, value, isWrite) =>
            {
                if (!isWrite) return;
                if (address >= BtBase && address < BtEnd)
                {
                    int lane = (int)(address & 0x0F);
                    btLane[lane]++;
                    if ((lane & 3) != 0 && firstLaneOtherThanLow < 0) firstLaneOtherThanLow = retiredNow;
                }
                else if (address >= P4Base && address < P4Base + 4)
                {
                    p4Count++;
                    if (p4Count <= 64)
                    {
                        p4.Append("  @" + retiredNow.ToString("N0") + " +" + (address - P4Base) + " = 0x" + value.ToString("X2") + "\n");
                    }
                }
            };

            const int batch = 4096;
            string stop = "budget used up";
            while (retiredNow < MaxInstructions)
            {
                long n = machine.Run(batch);
                retiredNow += n;
                if (n == 0) { stop = "Run() retired nothing"; break; }
                if (machine.M68K.State.HaltedFlag != 0) { stop = "CPU halted"; break; }
            }
            obmem.DebuggingEnabled = false;

            StringBuilder report = new StringBuilder();
            report.Append("instructions=" + retiredNow.ToString("N0") + " stop=" + stop + "\n");
            report.Append("Bt458 writes per byte offset in the port block:\n");
            string[] names = { "addr", "cmap", "ctrl", "omap" };
            for (int port = 0; port < 4; port++)
            {
                report.Append("  " + names[port] + ":");
                for (int b = 0; b < 4; b++)
                {
                    report.Append(" +" + (port * 4 + b).ToString("X") + "=" + btLane[port * 4 + b].ToString("N0"));
                }
                report.Append("\n");
            }
            report.Append("first write on a lane other than the port's first byte: "
                + (firstLaneOtherThanLow < 0 ? "never" : "@" + firstLaneOtherThanLow.ToString("N0")) + "\n");
            report.Append("P4 register writes (" + p4Count + ", first 64):\n" + p4);
            report.Append("P4 control byte now: 0x" + machine.Screens.CgFour!.P4ControlByte.ToString("X2") + "\n");

            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Sun3_SunOS_CgFour_bt458_trace.txt");
            File.WriteAllText(path, report.ToString());
            TestContext.Out.WriteLine(report.ToString());
            Assert.Pass("Diagnostic. See " + path);
        }

        /// <summary>
        /// Boot SunOS on the CG4, log in as root on the Sun keyboard, start sunview, and report
        /// the Bt458 and P4 register writes of each phase, with a PNG of the CG4 screen after
        /// login and at the end.
        /// </summary>
        /// <remarks>
        /// The console is the CG4, so nothing here reads the shell's answers: the keys are typed
        /// blind and the palette writes and the screen show what happened.
        /// </remarks>
        [Test]
        [Explicit("Needs the 1 GiB SunOS image and many minutes of CPU time.")]
        public void Sun3_60_SunOS411_CgFour_SunviewBt458AndP4Writes()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgfour" });
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            machine.Reset();

            BtTrace trace = new BtTrace();
            MemoryMapper obmem = ((SystemBus.SystemBus)machine.M68K.State.PhysicalBus!).GetSpaceMapper(Sun3Machine.SpaceObmem);
            obmem.DebuggingEnabled = true;
            obmem.MemoryAccessed += trace.OnAccess;

            StringBuilder report = new StringBuilder();
            string dir = TestContext.CurrentContext.TestDirectory;

            RunFor(machine, trace, MaxInstructions);
            report.Append(trace.Phase("boot"));
            File.WriteAllText(Path.Combine(dir, "Sun3_SunOS_CgFour_boot_bt458_writes.txt"), trace.TakeSequence());

            TypeSlowly(machine, trace, "root\r");
            RunFor(machine, trace, 400_000_000L);
            report.Append(trace.Phase("login as root"));
            trace.TakeSequence();
            WriteCgFour(machine, Path.Combine(dir, "Sun3_SunOS_CgFour_after_login.png"));

            TypeSlowly(machine, trace, "sunview\r");
            RunFor(machine, trace, 3_000_000_000L);
            report.Append(trace.Phase("sunview"));
            File.WriteAllText(Path.Combine(dir, "Sun3_SunOS_CgFour_sunview_bt458_writes.txt"), trace.TakeSequence());
            WriteCgFour(machine, Path.Combine(dir, "Sun3_SunOS_CgFour_sunview.png"));
            obmem.DebuggingEnabled = false;

            // The palette and overlay colours the Bt458 holds at the end, as 0xAARRGGBB.
            report.Append("palette now:\n");
            for (int i = 0; i < 256; i++)
            {
                report.Append((i % 8 == 0 ? "  " + i.ToString("X2") + ":" : "") + " " + machine.Screens.CgFour!.GetPaletteColor(i).ToString("X8") + (i % 8 == 7 ? "\n" : ""));
            }
            report.Append("overlay colours now:");
            for (int i = 0; i < 4; i++)
            {
                report.Append(" " + machine.Screens.CgFour!.GetOverlayColor(i).ToString("X8"));
            }
            report.Append("\nread mask 0x" + machine.Screens.CgFour!.Bt458ReadMask.ToString("X2") + " command 0x" + machine.Screens.CgFour!.Bt458Command.ToString("X2") + "\n");

            report.Append("P4 control byte now: 0x" + machine.Screens.CgFour!.P4ControlByte.ToString("X2") + "\n");
            report.Append("halted=" + machine.M68K.State.HaltedFlag + " PC=0x" + machine.M68K.State.PC.ToString("X8") + "\n");
            string path = Path.Combine(dir, "Sun3_SunOS_CgFour_sunview_trace.txt");
            File.WriteAllText(path, report.ToString());
            TestContext.Out.WriteLine(report.ToString());
            Assert.Pass("Diagnostic. See " + path);
        }

        /// <summary>
        /// Capital letters typed at the SunOS shell: once as text (the machine adds the Shift),
        /// once the way the Avalonia window sends them (a real Shift key held, then the text).
        /// </summary>
        /// <remarks>
        /// Reported 2026-10-28: in the app, Shift+W gives "w". The screen PNG shows what the shell
        /// echoed for each way of typing.
        /// </remarks>
        [Test]
        [Explicit("Needs the 1 GiB SunOS image and several minutes of CPU time.")]
        public void Sun3_60_SunOS411_CapitalLetters_AtTheShell()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgfour" });
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            machine.Reset();

            BtTrace trace = new BtTrace();
            string dir = TestContext.CurrentContext.TestDirectory;

            RunFor(machine, trace, MaxInstructions);
            TypeSlowly(machine, trace, "root\r");
            RunFor(machine, trace, 400_000_000L);

            // 1. As text: the machine wraps each capital in a Shift press and release.
            TypeSlowly(machine, trace, "echo one AbC\r");
            RunFor(machine, trace, 100_000_000L);

            // 2. As the window sends it: Shift held as a key, the capital as text.
            TypeSlowly(machine, trace, "echo two ");
            machine.KeyDown(HostKey.LeftShift);
            RunFor(machine, trace, 2_000_000L);
            TypeSlowly(machine, trace, "W");
            machine.KeyUp(HostKey.LeftShift);
            RunFor(machine, trace, 2_000_000L);
            TypeSlowly(machine, trace, "\r");
            RunFor(machine, trace, 100_000_000L);

            // 3. Shift held as a key, the letter as a key too (text input switched off).
            TypeSlowly(machine, trace, "echo three ");
            machine.KeyDown(HostKey.LeftShift);
            RunFor(machine, trace, 2_000_000L);
            machine.KeyDown(HostKey.W);
            RunFor(machine, trace, 2_000_000L);
            machine.KeyUp(HostKey.W);
            RunFor(machine, trace, 2_000_000L);
            machine.KeyUp(HostKey.LeftShift);
            RunFor(machine, trace, 2_000_000L);
            TypeSlowly(machine, trace, "\r");
            RunFor(machine, trace, 100_000_000L);

            string png = Path.Combine(dir, "Sun3_SunOS_CapitalLetters.png");
            WriteCgFour(machine, png);
            Assert.Pass("Diagnostic. See " + png);
        }

        /// <summary>
        /// Log in on the CG4 console and run SunOS's own commands that show which colour test
        /// programs are installed and how the Ethernet is set up, one screen PNG per command.
        /// </summary>
        /// <remarks>
        /// Answers, from the image itself: is there <c>/usr/demo</c> with its colour pictures,
        /// are <c>screenload</c>, <c>screendump</c> and <c>show</c> installed, is SunDiag
        /// there, and what address and host name <c>le0</c> has. Each command runs after a
        /// <c>clear</c>, so each PNG holds one answer.
        /// </remarks>
        [Test]
        [Explicit("Needs the 1 GiB SunOS image and several minutes of CPU time.")]
        public void Sun3_60_SunOS411_ListColourToolsAndNetwork()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgfour" });
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            machine.Reset();

            BtTrace trace = new BtTrace();
            string dir = TestContext.CurrentContext.TestDirectory;

            RunFor(machine, trace, MaxInstructions);
            TypeSlowly(machine, trace, "root\r");
            RunFor(machine, trace, 400_000_000L);

            string[] commands =
            {
                "ls -C /usr/demo",
                "ls -C /usr/demo/COLORPIX /usr/demo/MAPS",
                "ls -l /usr/bin/screenload /usr/bin/screendump /usr/demo/show /usr/bin/show",
                "ls -C /usr/diag /usr/diag/sundiag",
                "ifconfig -a",
                "cat /etc/hosts",
                // Where SunView takes its window colours from: the pastel palette entries
                // SunOS wrote are 227 255 225, 255 217 238, 212 220 255, 255 219 212,
                // 255 255 210 and 237 204 255 in decimal.
                "ls -l /.suntools; cat /.suntools",
                "head -40 /usr/lib/suntools",
            };
            for (int i = 0; i < commands.Length; i++)
            {
                TypeSlowly(machine, trace, "clear\r");
                RunFor(machine, trace, 50_000_000L);
                TypeSlowly(machine, trace, commands[i] + "\r");
                RunFor(machine, trace, 200_000_000L);
                WriteCgFour(machine, Path.Combine(dir, "Sun3_SunOS_tools_" + (i + 1) + ".png"));
            }
            Assert.Pass("Diagnostic. See Sun3_SunOS_tools_1.png to _" + commands.Length + ".png in " + dir);
        }

        /// <summary>
        /// Run Sun's own colour board test, SunDiag <c>color</c>, from the shell on the CG4
        /// console, with screen PNGs while it runs and every Bt458 write in order.
        /// </summary>
        /// <remarks>
        /// <para>SunDiag User's Guide 800-3818-10A (SunOS 4.1, 1990), section 5.5: the color test
        /// "checks the CG2 and CG4 frame buffer and color map", writes a pixrect, reads it back
        /// and steps through the colour map twenty colours at a time. Chapter 4: every test runs
        /// from the shell as "testname test_specific arguments, standard arguments", where u
        /// lists usage, v is verbose and p is a single pass; color takes D, the device.</para>
        /// <para>The exact form of the D argument is not shown in the guide, so the test prints
        /// the tool's own usage first (<c>color u</c>). The SunView start-up files are printed
        /// too: they are where the pastel window colours SunOS writes would come from.</para>
        /// </remarks>
        [Test]
        [Explicit("Needs the 1 GiB SunOS image and several minutes of CPU time.")]
        public void Sun3_60_SunOS411_SunDiagColorTest()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgfour" });
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);
            machine.Reset();

            BtTrace trace = new BtTrace();
            string dir = TestContext.CurrentContext.TestDirectory;

            RunFor(machine, trace, MaxInstructions);
            TypeSlowly(machine, trace, "root\r");
            RunFor(machine, trace, 400_000_000L);

            string[] commands =
            {
                "ls -l /.suntools; cat /.suntools",
                "head -40 /usr/lib/suntools",
                "ls -l /dev/cgfour0 /dev/fb /dev/bwtwo1",
                "cd /usr/diag/sundiag; ./color u",
            };
            for (int i = 0; i < commands.Length; i++)
            {
                TypeSlowly(machine, trace, "clear\r");
                RunFor(machine, trace, 50_000_000L);
                TypeSlowly(machine, trace, commands[i] + "\r");
                RunFor(machine, trace, 200_000_000L);
                WriteCgFour(machine, Path.Combine(dir, "Sun3_SunOS_sundiag_" + (i + 1) + ".png"));
            }

            MemoryMapper obmem = ((SystemBus.SystemBus)machine.M68K.State.PhysicalBus!).GetSpaceMapper(Sun3Machine.SpaceObmem);
            TypeSlowly(machine, trace, "clear\r");
            RunFor(machine, trace, 50_000_000L);
            trace.TakeSequence();
            obmem.DebuggingEnabled = true;
            obmem.MemoryAccessed += trace.OnAccess;
            TypeSlowly(machine, trace, "./color /dev/cgfour0 v p\r");
            for (int shot = 1; shot <= 6; shot++)
            {
                RunFor(machine, trace, 500_000_000L);
                WriteCgFour(machine, Path.Combine(dir, "Sun3_SunOS_sundiag_color_" + shot + ".png"));
            }
            obmem.DebuggingEnabled = false;
            File.WriteAllText(Path.Combine(dir, "Sun3_SunOS_sundiag_color_bt458_writes.txt"), trace.TakeSequence());
            Assert.Pass("Diagnostic. See Sun3_SunOS_sundiag_*.png in " + dir);
        }

        /// <summary>
        /// Run the machine for <paramref name="count"/> instructions, keeping the trace's
        /// instruction counter current.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="trace">The trace whose counter to advance.</param>
        /// <param name="count">Instructions to run.</param>
        private static void RunFor(Sun3Machine machine, BtTrace trace, long count)
        {
            long end = trace.Retired + count;
            while (trace.Retired < end)
            {
                long n = machine.Run(4096);
                trace.Retired += n;
                if (n == 0 || machine.M68K.State.HaltedFlag != 0) return;
            }
        }

        /// <summary>
        /// Type <paramref name="text"/> on the Sun keyboard, one character every two million
        /// instructions so the keyboard line's receive queue never overflows.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="trace">The trace whose counter to advance.</param>
        /// <param name="text">The characters to type.</param>
        private static void TypeSlowly(Sun3Machine machine, BtTrace trace, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                machine.TextInput(text[i]);
                RunFor(machine, trace, 2_000_000L);
            }
        }

        /// <summary>
        /// Write the CG4 screen as a PNG.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="path">Where to write it.</param>
        private static void WriteCgFour(Sun3Machine machine, string path)
        {
            uint[]? pixels = machine.Screens.CgFour!.GetDisplayBuffer();
            if (pixels != null)
            {
                Sun3ScreenPng.Write(path, pixels, 1152, 900);
            }
        }

        /// <summary>
        /// Counts Bt458 writes per byte offset of the port block and lists P4 register writes,
        /// one phase at a time.
        /// </summary>
        private sealed class BtTrace
        {
            /// <summary>Instructions retired so far.</summary>
            public long Retired;

            /// <summary>Bt458 writes per byte offset in the 16-byte port block, this phase.</summary>
            private readonly long[] _lane = new long[16];

            /// <summary>P4 register writes this phase, the first 64.</summary>
            private readonly StringBuilder _p4 = new StringBuilder();

            /// <summary>P4 register writes this phase.</summary>
            private int _p4Count;

            /// <summary>Most Bt458 writes kept in order, so a long phase cannot fill memory.</summary>
            private const int SequenceMax = 100_000;

            /// <summary>Every Bt458 write since the last <see cref="TakeSequence"/>, in order.</summary>
            private readonly StringBuilder _sequence = new StringBuilder();

            /// <summary>Bt458 writes in <see cref="_sequence"/>.</summary>
            private int _sequenceCount;

            /// <summary>
            /// Bus hook: record one byte access.
            /// </summary>
            /// <param name="address">The physical address.</param>
            /// <param name="value">The byte.</param>
            /// <param name="isWrite">True for a write.</param>
            public void OnAccess(uint address, byte value, bool isWrite)
            {
                if (!isWrite) return;
                if (address >= BtBase && address < BtEnd)
                {
                    _lane[address & 0x0F]++;
                    if (_sequenceCount < SequenceMax)
                    {
                        _sequenceCount++;
                        _sequence.Append("@" + Retired.ToString() + " +" + (address - BtBase).ToString("X") + " " + value.ToString("X2") + "\n");
                    }
                }
                else if (address >= P4Base && address < P4Base + 4)
                {
                    _p4Count++;
                    if (_p4Count <= 64)
                    {
                        _p4.Append("    @" + Retired.ToString("N0") + " +" + (address - P4Base) + " = 0x" + value.ToString("X2") + "\n");
                    }
                }
            }

            /// <summary>
            /// The counts of the phase that just ended, as text; the counts start again from zero.
            /// </summary>
            /// <param name="name">The phase name.</param>
            /// <returns>The report lines.</returns>
            public string Phase(string name)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("== " + name + " (to instruction " + Retired.ToString("N0") + ")\n");
                string[] names = { "addr", "cmap", "ctrl", "omap" };
                for (int port = 0; port < 4; port++)
                {
                    sb.Append("  " + names[port] + ":");
                    for (int b = 0; b < 4; b++)
                    {
                        sb.Append(" +" + (port * 4 + b).ToString("X") + "=" + _lane[port * 4 + b].ToString("N0"));
                    }
                    sb.Append("\n");
                }
                sb.Append("  P4 register writes: " + _p4Count + "\n" + _p4);
                System.Array.Clear(_lane);
                _p4.Clear();
                _p4Count = 0;
                return sb.ToString();
            }

            /// <summary>
            /// The Bt458 writes since the last call, one per line as instruction count, offset
            /// from the Bt458 base and value; the list starts again empty.
            /// </summary>
            /// <returns>The lines.</returns>
            public string TakeSequence()
            {
                string text = _sequence.ToString();
                _sequence.Clear();
                _sequenceCount = 0;
                return text;
            }
        }
    }
}
