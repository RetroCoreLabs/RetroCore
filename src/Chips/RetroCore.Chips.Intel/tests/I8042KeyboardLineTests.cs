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
    /// The serial line from the keyboard to the 8042: every byte is an 11-bit frame on the
    /// keyboard's clock, sent only while the controller lets the keyboard send.
    /// </summary>
    /// <remarks>
    /// IBM PC AT Technical Reference 1502494: page 1-31 "The keyboard sends data in a serial
    /// format using an 11-bit frame ... At the end of a transmission, the keyboard controller
    /// disables the interface until the system accepts the byte"; page 4-15 on line
    /// contention before and after the tenth clock.
    /// </remarks>
    [TestFixture]
    public sealed class I8042KeyboardLineTests
    {
        private const uint Data = 0x60;
        private const uint Status = 0x64;
        private const byte StatusObf = 0x01;
        private const byte CmdWriteCommandByte = 0x60;
        private const byte CmdReadCommandByte = 0x20;
        private const byte CmdDisableKeyboard = 0xAD;
        private const byte CmdEnableKeyboard = 0xAE;
        // Bit 6 too: the controller translates the keyboard's set 2 codes to set 1 (ROM 1503033,
        // 0185-01BA), so the set 1 codes these tests inject come back unchanged.
        private const byte CommandByteIrqEnabled = 0x41;

        /// <summary>
        /// A key press and its release are two bytes. Reading the first empties the output
        /// buffer and drops IRQ1, and it stays low while the release code crosses the line:
        /// it arrives at the 11th clock, not at the moment of the read. (QNX 4 reads port
        /// 0x60 and then waits for IRQ1's request bit to go away before it reads again.)
        /// </summary>
        [Test]
        public void The_next_byte_arrives_eleven_clocks_after_the_read_and_irq1_stays_low_until_then()
        {
            I8042Controller kbc = NewWithIrq(out bool[] irq);
            kbc.InjectScanCodes(new byte[] { 0x39, 0xB9 });   // space pressed, space released
            Assert.That(I8042Line.WaitForByte(kbc), Is.True);
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0x39));

            Assert.That(irq[0], Is.False, "IRQ1 drops with the read");
            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(0), "nothing in the buffer at the read");
            // The keyboard sends the release as two bytes, F0 29 (set 2); the controller
            // translates the pair into the one byte B9 (ROM 1503033, 01B4-01BA), so it is in
            // after two frames.
            I8042Line.Run(kbc, 2 * I8042Line.ClocksPerByte - 1);
            Assert.That(irq[0], Is.False, "still on the line one clock before the second frame ends");
            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(0));

            I8042Line.Run(kbc, 1);
            Assert.That(irq[0], Is.True, "the release code is in at the 11th clock");
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0xB9));
        }

        /// <summary>
        /// Page 4-15: "If line contention occurs before the rising edge of the tenth clock
        /// (parity bit), the keyboard buffer returns the 'data' and 'clock' lines to a positive
        /// level." Disabling the keyboard (AD) drives the clock line low; the byte stays in the
        /// keyboard and is sent again, in full, once the interface is enabled (AE).
        /// </summary>
        [Test]
        public void Disabling_the_keyboard_before_the_tenth_clock_keeps_the_byte_for_later()
        {
            I8042Controller kbc = NewWithIrq(out _);
            kbc.InjectScanCode(0x1E);
            I8042Line.Run(kbc, 5);
            kbc.WritePort(Status, CmdDisableKeyboard);
            I8042Line.Run(kbc, 20);
            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(0), "stopped by contention");

            kbc.WritePort(Status, CmdEnableKeyboard);
            I8042Line.Run(kbc, I8042Line.ClocksPerByte - 1);
            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(0), "sent again from the start bit");
            I8042Line.Run(kbc, 1);
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0x1E));
        }

        /// <summary>
        /// Page 4-15: "If contention does not occur by the tenth clock, the keyboard completes
        /// the transmission."
        /// </summary>
        [Test]
        public void Disabling_the_keyboard_after_the_tenth_clock_lets_the_byte_finish()
        {
            I8042Controller kbc = NewWithIrq(out _);
            kbc.InjectScanCode(0x1E);
            I8042Line.Run(kbc, 10);
            kbc.WritePort(Status, CmdDisableKeyboard);
            I8042Line.Run(kbc, 1);
            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(StatusObf));
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0x1E));
        }

        /// <summary>
        /// The controller answers a host command (read command byte) while a scan code is on
        /// the line. The answer takes the output buffer; the scan code that finishes meanwhile
        /// waits in the controller and follows when the host has read the answer.
        /// </summary>
        [Test]
        public void A_byte_that_lands_while_the_buffer_holds_a_controller_answer_follows_it()
        {
            I8042Controller kbc = NewWithIrq(out _);
            kbc.InjectScanCode(0x1E);
            I8042Line.Run(kbc, 3);
            kbc.WritePort(Status, CmdReadCommandByte);
            I8042Line.Run(kbc, I8042Line.ClocksPerByte);
            Assert.That(kbc.ReadPort(Data), Is.EqualTo(CommandByteIrqEnabled), "the command byte first");
            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(StatusObf), "the scan code is placed by the read");
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0x1E));
        }

        // A controller with the keyboard interrupt enabled; irq[0] follows IRQ1.
        private static I8042Controller NewWithIrq(out bool[] irq)
        {
            I8042Controller kbc = new I8042Controller(Data, "kbc");
            bool[] line = new bool[1];
            kbc.OnKeyboardIrq += asserted => line[0] = asserted;
            kbc.WritePort(Status, CmdWriteCommandByte);
            kbc.WritePort(Data, CommandByteIrqEnabled);
            irq = line;
            return kbc;
        }
    }
}
