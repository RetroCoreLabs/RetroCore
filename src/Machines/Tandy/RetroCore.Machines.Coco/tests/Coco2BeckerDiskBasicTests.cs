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
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Runs Disk BASIC on the CoCo 2 from a DriveWire server: HDB-DOS for the Becker port in the cartridge slot, the
    /// Becker port connected, then <c>DIR</c> and <c>RUN</c> of a program on the server's disk.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Needs three things that are not in the repository, and is skipped with the reason when one is missing:
    /// </para>
    /// <list type="bullet">
    /// <item><description>A Color BASIC and an Extended Color BASIC ROM in the Coco ROMs folder (Extended Color BASIC is
    /// the part that looks for a disk ROM at $C000).</description></item>
    /// <item><description><c>hdbdw3bck.rom</c> in the Coco ROMs folder: HDB-DOS for DriveWire 3 over the Becker port,
    /// CoCo 1/2 build, assembled from the Toolshed sources (hdbdos/Makefile: <c>hdbdw3bck.rom: FLAGS = -DDW -DLevel=1
    /// -DBECKER</c>).</description></item>
    /// <item><description>A DriveWire server named by <c>RETROCORE_BECKER_DECB_SERVER</c> (HOST:PORT) serving, as
    /// drive 0, a 35-track Disk BASIC disk that holds <c>BECKER.BAS</c>: an ASCII BASIC program whose only line is
    /// <c>10 PRINT "DRIVEWIRE OK"</c>. A RetroServer started with <c>--DriveWire:Port=PORT
    /// --DriveWire:Drives:0:Path=IMAGE --DriveWire:Drives:0:ReadOnly=true</c> is one.</description></item>
    /// </list>
    /// </remarks>
    [TestFixture]
    [Category("Coco")]
    [Category("Becker")]
    public class Coco2BeckerDiskBasicTests
    {
        /// <summary>
        /// Environment variable naming the DriveWire server (HOST:PORT) that serves the Disk BASIC test disk.
        /// </summary>
        public const string ServerVariable = "RETROCORE_BECKER_DECB_SERVER";

        private const string RomName = "hdbdw3bck.rom";
        private const int StartBudget = 20_000_000;
        private const int CommandBudget = 60_000_000;

        // The last bytes that crossed the Becker port, oldest first, so a stall shows the conversation that led to it.
        private const int TraceBytes = 256;
        private readonly byte[] _trace = new byte[TraceBytes];
        private readonly bool[] _traceToServer = new bool[TraceBytes];
        private long _traceCount;

        // The PC after each run slice, and the instructions the machine says it ran, for the failure report.
        private const int PcSamples = 16;
        private readonly uint[] _pcSamples = new uint[PcSamples];
        private int _pcSampleCount;
        private long _executed;

        [Test]
        public void HdbDos_ListsAndRunsAProgramFromTheServer()
        {
            string? server = Environment.GetEnvironmentVariable(ServerVariable);
            if (string.IsNullOrWhiteSpace(server))
                Assert.Ignore($"Set {ServerVariable} to the HOST:PORT of a DriveWire server serving the BECKER.BAS disk as drive 0.");

            Coco2Machine machine = new Coco2Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("The Color BASIC ROM is not in the Coco ROMs folder.");

            string romsDir = RetroCorePaths.GetMachineRomsRoot("Coco");
            string rom = Path.Combine(romsDir, RomName);
            if (!File.Exists(rom))
                Assert.Ignore($"{RomName} (HDB-DOS DriveWire Becker, CoCo 1/2) is not in {romsDir}.");

            try
            {
                machine.Cpu6809.TurboMode = true;
                machine.Becker.ByteTransferred += OnBeckerByte;
                machine.ConfigureFromArgs(new[] { "--becker=" + server, "--rom:cart=" + rom });
                Assert.That(machine.Becker.IsConnected, Is.True);
                Assert.That(machine.HasCartridgeRom, Is.True);

                // 1. Extended Color BASIC finds "DK" at $C000 and starts HDB-DOS, which signs on and gives OK.
                bool started = RunUntil(machine, StartBudget, "HDB-DOS");
                Assert.That(started, Is.True, $"HDB-DOS did not sign on.\n{Report(machine)}");
                Assert.That(RunUntil(machine, StartBudget, "OK"), Is.True, $"no OK prompt.\n{Report(machine)}");

                // 2. DIR reads the FAT and the directory of the server's disk over the Becker port.
                long before = machine.Becker.BytesReceived;
                Type(machine, "DIR\r");
                bool listed = RunUntil(machine, CommandBudget, "BECKER");
                TestContext.Out.WriteLine(ReadScreen(machine));
                Assert.That(listed, Is.True, $"DIR did not list BECKER.BAS.\n{Report(machine)}");
                Assert.That(machine.Becker.BytesReceived - before, Is.GreaterThan(256), "the directory sector came over the Becker port");

                // 3. RUN loads the program's sector and runs it.
                Type(machine, "RUN\"BECKER\"\r");
                bool ran = RunUntil(machine, CommandBudget, "DRIVEWIRE OK");
                TestContext.Out.WriteLine(ReadScreen(machine));
                Assert.That(ran, Is.True, $"RUN\"BECKER\" did not print DRIVEWIRE OK.\n{Report(machine)}");
            }
            finally
            {
                machine.Becker.Disconnect();
            }
        }

        /// <summary>
        /// Color BASIC's SOUND returns: it waits for the 60 Hz IRQ (PIA0 CB1) to count SNDDUR down to zero, so it only
        /// ends when that interrupt reaches the CPU. Disk BASIC beeps this way when it starts.
        /// </summary>
        /// <remarks>
        /// Needs only the Color BASIC ROM. It failed while the PIAs answered 4 bytes instead of 32: Color BASIC sets up
        /// PIA0 through $FF1C-$FF1F, so the control register kept its DDR select and the IRQ was never acknowledged.
        /// </remarks>
        [Test]
        public void ColorBasic_SoundCommand_Returns()
        {
            Coco2Machine machine = new Coco2Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("The Color BASIC ROM is not in the Coco ROMs folder.");

            machine.Cpu6809.TurboMode = true;
            Assert.That(RunUntil(machine, StartBudget, "OK"), Is.True, $"no OK prompt.\n{Report(machine)}");

            Type(machine, "SOUND100,1\r");
            Assert.That(RunUntil(machine, CommandBudget, "SOUND100,1"), Is.True, $"the command was not typed.\n{Report(machine)}");

            // BASIC prints OK on the line after the command once SOUND has returned.
            bool done = false;
            for (int used = 0; used < CommandBudget && !done; used += 200_000)
            {
                _executed += machine.Run(maxInstructions: 200_000);
                string screen = ReadScreen(machine);
                int typed = screen.IndexOf("SOUND100,1", StringComparison.Ordinal);
                done = typed >= 0 && screen.IndexOf("OK", typed, StringComparison.Ordinal) > typed;
            }

            Assert.That(done, Is.True, $"SOUND did not return.\n{Report(machine)}");
        }

        private void OnBeckerByte(byte value, bool toServer)
        {
            int slot = (int)(_traceCount % TraceBytes);
            _trace[slot] = value;
            _traceToServer[slot] = toServer;
            _traceCount++;
        }

        // The screen, the CPU position, the byte counts and the traced Becker bytes as runs of ">" (guest to server)
        // and "<" (server to guest).
        private string Report(Coco2Machine machine)
        {
            StringBuilder sb = new StringBuilder(ReadScreen(machine));
            sb.Append($"PC=${machine.Cpu6809.Registers.PC:X4} executed={_executed} Becker sent={machine.Becker.BytesSent} received={machine.Becker.BytesReceived}");
            // Color BASIC's SOUND waits for the 60 Hz IRQ to count SNDDUR ($8D) down (bas.asm BIRQSV); the IRQ comes
            // from PIA0 port B (CB1, control register $FF03 bit 0 enables it) through the RAM vector at $010C.
            RetroCore.Abstractions.ISystemBus bus = machine.Bus;
            sb.Append($"\nCC=${(byte)machine.Cpu6809.Registers.CC:X2} $FF01=${bus.ReadMemory(0xFF01):X2} $FF03=${bus.ReadMemory(0xFF03):X2} SNDDUR=${bus.ReadMemory(0x8D):X2}{bus.ReadMemory(0x8E):X2} TIMVAL=${bus.ReadMemory(0x112):X2}{bus.ReadMemory(0x113):X2}"
                + $" IRQ vector $010C: {bus.ReadMemory(0x10C):X2} {bus.ReadMemory(0x10D):X2} {bus.ReadMemory(0x10E):X2}"
                + $" CPU pending=${machine.Cpu6809.Registers.State.PendingIrqMask:X2} latchQ=${machine.Cpu6809.Registers.State.IrqLatchQ:X2}"
                + $" vector $FFF8: {bus.ReadMemory(0xFFF8):X2}{bus.ReadMemory(0xFFF9):X2}");
            sb.Append("\nPC after each slice:");
            int firstSample = _pcSampleCount > PcSamples ? _pcSampleCount - PcSamples : 0;
            for (int i = firstSample; i < _pcSampleCount; i++)
            {
                sb.Append(" $").Append(_pcSamples[i % PcSamples].ToString("X4"));
            }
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

        // Queues the text on the keyboard; the matrix presses one key at a time as the ROM scans.
        private static void Type(Coco2Machine machine, string text)
        {
            IMatrixKeyboardMachine keyboard = machine;
            for (int i = 0; i < text.Length; i++)
            {
                keyboard.QueueChar(text[i]);
            }
        }

        private bool RunUntil(Coco2Machine machine, int budget, string text)
        {
            for (int used = 0; used < budget; used += 200_000)
            {
                _executed += machine.Run(maxInstructions: 200_000);
                _pcSamples[_pcSampleCount % PcSamples] = machine.Cpu6809.Registers.PC;
                _pcSampleCount++;
                if (ReadScreen(machine).Contains(text, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        // The 32x16 text page at $0400. Measured on this screen: BASIC stores @ and A-Z ($40-$5F) as themselves and
        // space, digits and punctuation ($20-$3F) with $40 added ($60-$7F), so "1.5" reads $71 $6E $75. Anything else
        // (lower case, graphics) is shown as '.'. Lines are split so a word cannot run across two rows by accident.
        private static string ReadScreen(Coco2Machine machine)
        {
            StringBuilder sb = new StringBuilder(16 * 33);
            for (int i = 0; i < 512; i++)
            {
                byte b = machine.Bus.ReadMemory((uint)(0x0400 + i));
                sb.Append(b >= 0x60 && b < 0x80 ? (char)(b - 0x40) : (b >= 0x40 && b < 0x60 ? (char)b : '.'));
                if ((i & 31) == 31) sb.Append('\n');
            }

            return sb.ToString();
        }
    }
}
