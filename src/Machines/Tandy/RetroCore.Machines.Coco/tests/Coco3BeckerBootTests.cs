//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Boots NitrOS-9 on the CoCo 3 from a DriveWire server through the Becker port: HDB-DOS loads the kernel track
    /// over DriveWire, the kernel's boot module loads OS9Boot the same way, the shell lists the DriveWire disk, and
    /// <c>date</c> shows the time the server sent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Needs two things that are not in the repository, and is skipped with the reason when either is missing:
    /// </para>
    /// <list type="bullet">
    /// <item><description>A DriveWire server serving a CoCo 3 NitrOS-9 Becker build (for example
    /// NOS9_6809_L2_v030300_coco3_becker.dsk) as drive 0, named by <c>RETROCORE_BECKER_SERVER</c> as HOST:PORT. A
    /// RetroServer started with <c>--DriveWire:Port=PORT --DriveWire:Drives:0:Path=IMAGE
    /// --DriveWire:Drives:0:ReadOnly=true</c> is one.</description></item>
    /// <item><description><c>hdbdw3bc3.rom</c> in the Coco ROMs folder: HDB-DOS for DriveWire 3 over the Becker port,
    /// CoCo 3 build. It is assembled from the Toolshed sources (hdbdos/Makefile: <c>hdbdw3bc3.rom: FLAGS = -DDW
    /// -DLevel=2 -DBECKER</c>); the Toolshed release archives carry no ROM images.</description></item>
    /// </list>
    /// <para>
    /// The DriveWire builds of NitrOS-9 do not ask for the time at boot: their startup file runs <c>date -t</c>, and
    /// Clock2 (level1/modules/clock2_dw.asm) asks the server for the time with OP_TIME only when the Level 2 Clock
    /// calls its GetTime entry, which it does once a minute ("Modified to call real time clocks on every minute ONLY",
    /// level2/modules/clock.asm). Until the first minute ends the clock runs from the build date in the image, so the
    /// boot screen shows that date. The test therefore waits for one OP_TIME answer after the shell prompt before it
    /// types <c>date</c>.
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("Coco3")]
    [Category("NitrOS9Boot")]
    [Category("Becker")]
    public class Coco3BeckerBootTests
    {
        /// <summary>
        /// Environment variable naming the DriveWire server (HOST:PORT) that serves the NitrOS-9 Becker disk as drive 0.
        /// </summary>
        public const string ServerVariable = "RETROCORE_BECKER_SERVER";

        private const string RomName = "hdbdw3bc3.rom";

        private const int RomStartBudget = 10_000_000;
        private const int KernelBootBudget = 300_000_000;
        private const int ShellBudget = 150_000_000;

        // The Shell+ prompt of these builds: the current data directory /DD, then a colon.
        private const string Prompt = "/DD:";

        // The last bytes that crossed the Becker port, oldest first, so a stall shows the conversation that led to it.
        private const int TraceBytes = 600;
        private readonly byte[] _trace = new byte[TraceBytes];
        private readonly bool[] _traceToServer = new bool[TraceBytes];
        private long _traceCount;

        // How many guest requests started with each byte (the DriveWire opcode), and the server's answers to OP_TIME.
        private readonly int[] _requests = new int[256];
        private readonly StringBuilder _timeReplies = new StringBuilder();
        private bool _lastToServer;
        private int _timeReplyLeft;
        private int _timeRepliesComplete;

        /// <summary>
        /// Power on with HDB-DOS, type DOS, list the disk, and check the date came from the server.
        /// </summary>
        [Test]
        public void BeckerDisk_BootsNitrOs9ToAWorkingShell()
        {
            string? server = Environment.GetEnvironmentVariable(ServerVariable);
            if (string.IsNullOrWhiteSpace(server))
                Assert.Ignore($"Set {ServerVariable} to the HOST:PORT of a DriveWire server serving a CoCo 3 NitrOS-9 Becker disk as drive 0.");

            Coco3Machine machine = new Coco3Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("coco3.rom (the CoCo 3 system ROM) is not in the Coco ROMs folder.");

            string romsDir = RetroCorePaths.GetMachineRomsRoot("Coco");
            string rom = Path.Combine(romsDir, RomName);
            if (!File.Exists(rom))
                Assert.Ignore($"{RomName} (HDB-DOS DriveWire Becker, CoCo 3) is not in {romsDir}.");

            try
            {
                machine.Cpu6809.TurboMode = true;
                machine.Becker.ByteTransferred += OnBeckerByte;
                machine.ConfigureFromArgs(new[] { "--rom:disk=" + rom, "--becker=" + server });
                Assert.That(machine.Becker.IsConnected, Is.True);

                // 1. HDB-DOS starts and shows OK.
                bool atOk = Coco3NitrOs9BootTests.RunUntil(machine, RomStartBudget, "OK");
                Report(machine, "after the ROM start");
                Assert.That(atOk, Is.True, $"HDB-DOS never showed OK.\n{Coco3NitrOs9BootTests.ReadScreen(machine)}");

                // 2. DOS reads the kernel track from DriveWire drive 0; the kernel's boot module reads OS9Boot over
                //    DriveWire; the startup file prints the banner and starts the shell, whose prompt names the
                //    current data directory /DD, the DriveWire disk.
                Coco3NitrOs9BootTests.TypeSlowly(machine, "DOS\r");
                bool prompt = Coco3NitrOs9BootTests.RunUntil(machine, KernelBootBudget, Prompt);
                Report(machine, "after DOS");
                Assert.That(prompt, Is.True, $"NitrOS-9 did not reach the shell prompt.\n{Coco3NitrOs9BootTests.ReadScreen(machine)}");
                Assert.That(Coco3NitrOs9BootTests.ReadScreen(machine), Does.Contain("with DriveWire 4"),
                    "the startup file's banner is missing");

                // 3. The shell runs a command that reads the DriveWire disk.
                Coco3NitrOs9BootTests.TypeSlowly(machine, "DIR\r");
                bool listed = Coco3NitrOs9BootTests.RunUntil(machine, ShellBudget, "DIRECTORY OF");
                Report(machine, "after dir");
                Assert.That(listed, Is.True, $"NitrOS-9 booted but the shell did not list the disk.\n{Coco3NitrOs9BootTests.ReadScreen(machine)}");

                // Every sector came through the Becker port: OS9Boot alone is over 25 KB.
                Assert.That(machine.Becker.BytesReceived, Is.GreaterThan(25_000));

                // 4. Once Clock2 has had the time from the server (OP_TIME, once a minute), date shows the server's
                //    year, not the build date the clock started from. A reply that came during the boot does not count:
                //    measured here, one arrives during the boot, yet D.Time at the prompt still holds the build date
                //    (79 09 13 = 2021-09-19), so the boot sets the clock again after that answer.
                int repliesAtPrompt = _timeRepliesComplete;
                int used = 0;
                while (_timeRepliesComplete == repliesAtPrompt && used < ShellBudget)
                {
                    machine.Run(maxInstructions: 1_000_000);
                    used += 1_000_000;
                }

                Assert.That(_timeRepliesComplete, Is.GreaterThan(repliesAtPrompt), "Clock2 never asked the server for the time after the boot");
                Coco3NitrOs9BootTests.TypeSlowly(machine, "DATE\r");
                string year = DateTime.Now.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
                bool dated = Coco3NitrOs9BootTests.RunUntil(machine, ShellBudget, ", " + year);
                Report(machine, "after date");
                Assert.That(dated, Is.True, $"date did not show {year}, the year the server sent.\n{Coco3NitrOs9BootTests.ReadScreen(machine)}");
            }
            finally
            {
                machine.Becker.Disconnect();
            }
        }

        private void OnBeckerByte(byte value, bool toServer)
        {
            int slot = (int)(_traceCount % TraceBytes);
            _trace[slot] = value;
            _traceToServer[slot] = toServer;
            _traceCount++;

            if (toServer && !_lastToServer)
            {
                _requests[value]++;
                // OP_TIME ($23): the server answers with six bytes, year-1900 month day hour minute second.
                if (value == 0x23)
                {
                    _timeReplyLeft = 6;
                    _timeReplies.Append("\n  OP_TIME ->");
                }
            }
            else if (!toServer && _timeReplyLeft > 0)
            {
                _timeReplies.Append(' ').Append(value.ToString("X2"));
                _timeReplyLeft--;
                if (_timeReplyLeft == 0)
                    _timeRepliesComplete++;
            }

            _lastToServer = toServer;
        }

        // The traced bytes as lines of ">" (guest to server) or "<" (server to guest) runs.
        private string DescribeTrace()
        {
            StringBuilder sb = new StringBuilder();
            long first = _traceCount > TraceBytes ? _traceCount - TraceBytes : 0;
            bool? direction = null;
            for (long i = first; i < _traceCount; i++)
            {
                int slot = (int)(i % TraceBytes);
                if (direction != _traceToServer[slot])
                {
                    direction = _traceToServer[slot];
                    sb.Append('\n').Append(direction.Value ? "> " : "< ");
                }

                sb.Append(_trace[slot].ToString("X2")).Append(' ');
            }

            return sb.ToString();
        }

        private void Report(Coco3Machine machine, string label)
        {
            TestContext.Out.WriteLine($"--- {label}: PC=${machine.Cpu6809.Registers.PC:X4} instructions={machine.Cpu6809.TotalInstructionsExecuted}"
                + $" Becker sent={machine.Becker.BytesSent} received={machine.Becker.BytesReceived} ---");
            TestContext.Out.WriteLine(Coco3NitrOs9BootTests.ReadScreen(machine));
            // NitrOS-9 Level 2 keeps the system time in direct page $28-$2D: D.Year (year-1900), D.Month, D.Day,
            // D.Hour, D.Min, D.Sec (defs/os9.d). Read through the CPU's current map, which is the system map while the
            // kernel idles.
            StringBuilder clock = new StringBuilder("D.Time ($28-$2D, CPU map):");
            for (ushort a = 0x28; a <= 0x2D; a++)
                clock.Append(' ').Append(machine.Gime.ReadCpu(a).ToString("X2"));
            TestContext.Out.WriteLine(clock.ToString());
            StringBuilder opcodes = new StringBuilder("Requests by first byte:");
            for (int op = 0; op < 256; op++)
            {
                if (_requests[op] > 0)
                    opcodes.Append(' ').Append(op.ToString("X2")).Append('x').Append(_requests[op]);
            }

            TestContext.Out.WriteLine(opcodes.ToString() + _timeReplies.ToString());
            TestContext.Out.WriteLine("Becker traffic, last " + TraceBytes + " bytes:" + DescribeTrace());
        }
    }
}
