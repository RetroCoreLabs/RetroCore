//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Intel.Keyboard.I8042;
using NUnit.Framework;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// Tests for the 8042 keyboard-controller behavioral model — the AT BIOS POST
    /// handshake (self-test, status bits, command byte), keyboard scan-code delivery
    /// (OBF + IRQ1), the output-port A20 / CPU-reset lines, and the debug-safe Peek
    /// contract.
    /// </summary>
    [TestFixture]
    public class I8042ControllerTests
    {
        private const uint Data = 0x60;
        private const uint Status = 0x64;

        private const byte StatusObf = 0x01;
        private const byte StatusIbf = 0x02;
        private const byte StatusSys = 0x04;

        private static I8042Controller New() => new I8042Controller(Data, "kbc");

        /// <summary>
        /// The self-test command (0xAA) responds 0x55 and leaves the system flag as it was.
        /// </summary>
        /// <remarks>
        /// IBM AT 8042 ROM 1503033: the system flag is the chip's F0 flag, cleared by a chip
        /// reset and changed only when the host writes the command byte (ROM 052E, 054C);
        /// the self test (ROM 0700-008A) never touches it. The BIOS sets it itself by writing
        /// the command byte with bit 2 set.
        /// </remarks>
        [Test]
        public void SelfTest_Returns55_AndLeavesSystemFlag()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xAA);

            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(StatusObf), "OBF set after self-test");
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0x55), "self-test pass code");
            Assert.That(kbc.ReadPort(Status) & StatusSys, Is.EqualTo(0), "SYS flag still clear after a chip reset and self test");

            kbc.WritePort(Status, 0x60);
            kbc.WritePort(Data, 0x04);     // command byte bit 2 = system flag
            Assert.That(kbc.ReadPort(Status) & StatusSys, Is.EqualTo(StatusSys), "SYS flag set by the command byte");
        }

        /// <summary>IBF always reads 0 — writes are consumed synchronously, so the BIOS's IBF-wait passes.</summary>
        [Test]
        public void Status_IbfAlwaysClear()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xAA);
            kbc.WritePort(Data, 0x00);
            Assert.That(kbc.ReadPort(Status) & StatusIbf, Is.EqualTo(0), "IBF must read 0");
        }

        /// <summary>An injected scan code surfaces at the data port with OBF set, and (when enabled) raises IRQ1.</summary>
        [Test]
        public void InjectScanCode_SetsObf_AndRaisesIrq1WhenEnabled()
        {
            I8042Controller kbc = New();
            bool irq = false;
            kbc.OnKeyboardIrq += a => irq = a;

            // Enable the keyboard IRQ via the command byte (write controller RAM 0).
            kbc.WritePort(Status, 0x60);   // "write command byte"
            kbc.WritePort(Data, 0x41);     // bit 0 = keyboard IRQ enable, bit 6 = translate set 2 to set 1

            kbc.InjectScanCode(0x1E);
            Assert.That(I8042Line.WaitForByte(kbc), Is.True, "the code crosses the keyboard line");
            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(StatusObf));
            Assert.That(irq, Is.True, "IRQ1 asserted with a code waiting");
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0x1E));
            Assert.That(irq, Is.False, "IRQ1 de-asserted after the data read");
        }

        /// <summary>
        /// Writing the output port (command 0xD1) updates A20 and pulsing reset fires OnCpuReset.
        /// </summary>
        /// <remarks>
        /// IBM AT 8042 ROM 1503033, 0045: the ROM writes the output port CF at reset, so A20
        /// is ON at power-on. The test switches it off and on again to see both changes.
        /// </remarks>
        [Test]
        public void OutputPort_DrivesA20_AndReset()
        {
            I8042Controller kbc = New();
            Assert.That(kbc.A20Enabled, Is.True, "A20 on at power-on (ROM 0045: output port CF)");
            bool a20 = true;
            int resets = 0;
            kbc.OnA20Changed += s => a20 = s;
            kbc.OnCpuReset += () => resets++;

            // Output port with A20 (bit 1) clear and reset line high (bit 0).
            kbc.WritePort(Status, 0xD1);
            kbc.WritePort(Data, 0x01);
            Assert.That(a20, Is.False);
            Assert.That(kbc.A20Enabled, Is.False);

            // Output port with A20 (bit 1) set and reset line high (bit 0).
            kbc.WritePort(Status, 0xD1);
            kbc.WritePort(Data, 0x03);
            Assert.That(a20, Is.True);
            Assert.That(kbc.A20Enabled, Is.True);

            // Command 0xFE pulses the CPU reset line.
            kbc.WritePort(Status, 0xFE);
            Assert.That(resets, Is.EqualTo(1));
        }

        /// <summary>Peeking the data port returns the waiting byte without consuming it or lowering IRQ1.</summary>
        [Test]
        public void Peek_DoesNotConsumeOutputBuffer()
        {
            I8042Controller kbc = New();
            // Translation on (command byte bit 6), so the key arrives as its set 1 code.
            kbc.WritePort(Status, 0x60);
            kbc.WritePort(Data, 0x40);
            kbc.InjectScanCode(0x1E);
            I8042Line.WaitForByte(kbc);

            Assert.That(kbc.PeekPort(Data), Is.EqualTo((byte)0x1E), "peek sees the byte");
            Assert.That(kbc.PeekPort(Data), Is.EqualTo((byte)0x1E), "peek must NOT consume it");
            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(StatusObf), "OBF still set after peek");

            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0x1E), "live read returns it");
            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(0), "OBF cleared after the live read");
        }

        /// <summary>The controller decodes only ports 0x60 and 0x64, not 0x61-0x63.</summary>
        [Test]
        public void IsMappedPort_OnlyDecodes60And64()
        {
            I8042Controller kbc = New();
            Assert.That(kbc.IsMappedPort(0x60), Is.True);
            Assert.That(kbc.IsMappedPort(0x64), Is.True);
            Assert.That(kbc.IsMappedPort(0x61), Is.False);
            Assert.That(kbc.IsMappedPort(0x62), Is.False);
            Assert.That(kbc.IsMappedPort(0x63), Is.False);
        }
    }
}
