//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.TdvFamily;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// What the real firmwares do with a coordinate byte of 7Fh or FFh inside a drawing (after GS).
    /// </summary>
    /// <remarks>
    /// Asked by RetroTerm, 18 December 2026 (its PLAN.md item X2): NOTIS-BG sends 7Fh as a low-Y byte
    /// (60h + 31), and RetroTerm dropped it as a DEL until 9092add3. Whether a byte with bit 7 set
    /// (FFh) is also a coordinate in a drawing was not known; this replays it through the unpatched
    /// main board and TD720 firmwares and counts the dots of the longest lit row.
    /// </remarks>
    [TestFixture]
    public class Tdv2200DrawingHighByteTests
    {
        private const int BootInstructions = 21_000_000;

        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.DrawingHighByteTests", Guid.NewGuid().ToString("N"));

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            if (Directory.Exists(s_nvramScratch))
            {
                Directory.Delete(s_nvramScratch, true);
            }
        }

        /// <summary>
        /// A vector from X 0 to X 1023 at Y 63: high Y 21h, low Y 7Fh (or FFh), high X, low X.
        /// </summary>
        /// <param name="lowY">
        /// The low-Y byte sent for both end points.
        /// </param>
        /// <param name="row">
        /// The dot line it is on.
        /// </param>
        /// <returns>
        /// The number of lit dots in the busiest dot line of the graphics picture.
        /// </returns>
        private static int LongestRow(byte lowY, out int row)
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            Send(machine, line, new byte[] { 0x1F, 0x1B, 0x0C });
            machine.Run(3_000_000);
            Send(machine, line, new byte[] { 0x1F, 0x1D, 0x21, lowY, 0x20, 0x40, 0x21, lowY, 0x3F, 0x5F, 0x1F, 0x18 });
            machine.Run(3_000_000);

            IDisplayChip screen = machine.CombinedDisplay;
            uint[] frame = screen.GetDisplayBuffer()!;
            int width = Tdv2200CombinedDisplay.PixelWidth;
            int height = Tdv2200CombinedDisplay.PixelHeight;
            int best = 0;
            row = -1;
            for (int y = 0; y < height; y++)
            {
                int lit = 0;
                for (int x = 0; x < width; x++)
                {
                    if (frame[(y * width) + x] == TdvDisplay.ForegroundColour)
                    {
                        lit++;
                    }
                }

                if (lit > best)
                {
                    best = lit;
                    row = y;
                }
            }

            return best;
        }

        /// <summary>
        /// 7Fh and FFh as the low-Y byte draw the same vector on the same dot line: in a drawing the
        /// firmware reads bit 7 away, and FFh is a coordinate exactly as 7Fh is.
        /// </summary>
        /// <remarks>
        /// Measured 18 December 2026 through both unpatched firmwares: 720 dots on one dot line for each.
        /// </remarks>
        [Test]
        public void LowYByte7F_And_FF_InADrawing_DrawTheSameVector()
        {
            int with7F = LongestRow(0x7F, out int row7F);
            int withFF = LongestRow(0xFF, out int rowFF);
            TestContext.Out.WriteLine("longest lit row: 7Fh " + with7F + " dots on line " + row7F + ", FFh " + withFF + " dots on line " + rowFF);
            Assert.That(with7F, Is.GreaterThan(600), "7Fh is a coordinate: the whole vector is drawn");
            Assert.That(withFF, Is.EqualTo(with7F), "FFh draws as many dots");
            Assert.That(rowFF, Is.EqualTo(row7F), "FFh draws on the same dot line");
        }

        private static void Send(TDV2200Machine machine, IMachineConsole line, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                Assert.That(line.TryWriteByte(bytes[i]), Is.True);
                machine.Run(50_000);
            }
        }

        private static TDV2200Machine BootedOnline(out IMachineConsole line)
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.CpuSpeedFactor = 1;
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
