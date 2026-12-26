//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The power-on line self test, which loops the line interface back on itself, against a host
    /// that is already talking.
    /// </summary>
    /// <remarks>
    /// <para><b>The report</b></para>
    /// Connecting the serial port and switching the terminal on stopped it with "ERROR NO.:13".
    /// <para><b>What the firmware is doing</b></para>
    /// The self test at ROM 0x0C38 clears bit 6 of control port 2 (/BAC, the line interface's
    /// loop-back), then transmits 0x55 and 0x2A on channel A and reads each one back. A byte that
    /// comes back different is error 0x13 at ROM 0x0CAE; a byte that does not come back at all is
    /// 0x14 at 0x0CA9; the DTR and RTS loop checks before it give 0x12 at 0x0CA4. The number is
    /// shown in hex, which is what the firmware's own state says: the setup-table error path at
    /// ROM 0x0B63 leaves the failing record's address in RAM 0x5E03, and after this failure that
    /// cell held 0, so the table walk was not what stopped it.
    /// <para><b>What we were getting wrong</b></para>
    /// /BAC fed the transmitter back into the receiver, and left the outside line connected to
    /// both. With a host talking, one of the host's characters was sitting in the receiver when
    /// the firmware read back what it had just sent, so the comparison failed. A looped-back line
    /// interface is disconnected from the line in both directions; that is now what it does, and
    /// the host's bytes wait in the port's ring until the test is over.
    /// </remarks>
    [TestFixture]
    public class Tdv2215LineSelfTestTests
    {
        /// <summary>
        /// The parameter bytes out of the live terminal's own saved setup image, read 2026-09-06:
        /// online, block cursor.
        /// </summary>
        private static readonly byte[] SavedParameters =
        {
            0x00, 0x1a, 0x10, 0xa1, 0x00, 0x00, 0x00, 0x20, 0x10, 0x00, 0x00,
        };

        /// <summary>
        /// That image's power-on test table: byte 0x50, twelve records, byte 0x5F.
        /// </summary>
        private static readonly byte[] SavedTestTable =
        {
            0x80, 0xa4, 0xa4, 0x92, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x80,
        };

        private static string Screen(TDV2215Machine machine)
        {
            StringBuilder screen = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                string text = machine.Display.GetRowText(row).TrimEnd('.');
                if (text.Length > 0) screen.Append(row.ToString("D2")).Append(": ").Append(text).Append('\n');
            }
            return screen.ToString();
        }

        private static TDV2215Machine WithSavedSetup()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            for (int i = 0; i < SavedParameters.Length; i++)
            {
                machine.Earom.ProgramPackedByte(i, SavedParameters[i]);
            }
            for (int i = 0; i < SavedTestTable.Length; i++)
            {
                machine.Earom.ProgramPackedByte(0x50 + i, SavedTestTable[i]);
            }
            return machine;
        }

        private static void AttachOpenHost(TDV2215Machine machine)
        {
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            Assert.That(machine.CharacterDevices.Attach(line.Name, new FakeTransport(), "fake"), Is.True);
        }

        /// <summary>
        /// Boots with bytes arriving all the way through the power-on test, feeding eight of them
        /// between every slice of instructions.
        /// </summary>
        private static TDV2215Machine BootWithAHostTalking()
        {
            TDV2215Machine machine = WithSavedSetup();
            AttachOpenHost(machine);
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            machine.Reset();

            byte value = 0x41;
            for (int slice = 0; slice < 300; slice++)
            {
                for (int i = 0; i < 8; i++)
                {
                    line.TryWriteByte(value);
                    value = value == 0x5A ? (byte)0x41 : (byte)(value + 1);
                }
                machine.Run(50_000);
            }
            return machine;
        }

        /// <summary>
        /// A host that is already talking when the terminal is switched on does not fail its line
        /// self test. This is the reported fault.
        /// </summary>
        [Test]
        public void AHostTalkingThroughThePowerOnTest_DoesNotFailTheLineSelfTest()
        {
            TDV2215Machine machine = BootWithAHostTalking();

            string screen = Screen(machine);
            Assert.That(screen, Does.Not.Contain("ERROR"),
                "a talking host must not disturb the line self test:\n" + screen);
        }

        /// <summary>
        /// What the host sent while the line was looped back is not thrown away: it arrives once
        /// the self test lets go of the line, so the first thing a host says is not lost.
        /// </summary>
        [Test]
        public void BytesSentDuringTheSelfTest_ArriveOnceItIsOver()
        {
            TDV2215Machine machine = BootWithAHostTalking();

            string row = machine.Display.GetRowText(0).TrimEnd('.');
            Assert.That(row.Length, Is.GreaterThan(0), "the host's text reaches the screen");
            for (int i = 0; i < row.Length; i++)
            {
                Assert.That(row[i], Is.InRange('A', 'Z'), "and it is the host's own characters: " + row);
            }
        }

        /// <summary>
        /// The self test still passes with no host at all, which is the case every other boot test
        /// covers; here to keep the two side by side.
        /// </summary>
        [Test]
        public void WithNoHostAtAll_TheSelfTestStillPasses()
        {
            TDV2215Machine machine = WithSavedSetup();
            machine.Reset();
            machine.Run(15_000_000);

            string screen = Screen(machine);
            Assert.That(screen, Does.Not.Contain("ERROR"), screen);
        }

        /// <summary>
        /// An open host on the line. Bytes are not carried; the tests write to the port directly.
        /// </summary>
        private sealed class FakeTransport : IConsoleTransport
        {
            public ConsoleTransportState State { get; set; } = ConsoleTransportState.Open;
            public string Name => "fake";
            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }
            public void Attach(IMachineConsole console) { }
            public void Detach() { State = ConsoleTransportState.Closed; }
        }
    }
}
