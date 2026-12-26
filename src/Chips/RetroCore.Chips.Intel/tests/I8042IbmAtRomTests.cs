//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Chips.Intel.Keyboard.I8042;
using NUnit.Framework;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// The 8042 controller commands, checked against the IBM PC/AT keyboard controller ROM
    /// (IBM part 1503033, 1983).
    /// </summary>
    /// <remarks>
    /// The source is the commented disassembly of that ROM by A. Tarpai (pcjs.org,
    /// machines/pcx86/ibm/keyboard/8042_1503033.TXT). Each test names the ROM addresses it
    /// checks.
    /// </remarks>
    [TestFixture]
    public class I8042IbmAtRomTests
    {
        private const uint Data = 0x60;
        private const uint Status = 0x64;
        private const byte StatusObf = 0x01;
        private const byte StatusSys = 0x04;
        private const byte StatusAux = 0x20;
        private const byte StatusTimeout = 0x40;

        /// <summary>
        /// Self test (ROM 0700-008A) answers 55 and leaves the command byte 10 (keyboard
        /// disabled), A20 on (output port CF) and RAM 2B = 20.
        /// </summary>
        [Test]
        public void Self_test_answers_55_and_sets_the_start_values()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xD1);
            kbc.WritePort(Data, 0x01);   // A20 off first, so the self test has to switch it on

            kbc.WritePort(Status, 0xAA);
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0x55));
            Assert.That(kbc.A20Enabled, Is.True, "ROM 0702: output port CF");
            Assert.That(kbc.OutputPort, Is.EqualTo((byte)0xCF));
            Assert.That(ReadCommand(kbc, 0x20), Is.EqualTo((byte)0x10), "ROM 0064: command byte 10");
            Assert.That(ReadCommand(kbc, 0x2B), Is.EqualTo((byte)0x20), "ROM 007F: RAM 2B = 20");
        }

        /// <summary>
        /// Self test does not change the system flag: only writing the command byte does (ROM
        /// 052E, 054C are the only places F0 changes).
        /// </summary>
        [Test]
        public void Self_test_leaves_the_system_flag_alone()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xAA);
            kbc.ReadPort(Data);
            Assert.That(kbc.ReadPort(Status) & StatusSys, Is.EqualTo(0), "self test does not set it");

            kbc.WritePort(Status, 0x60);
            kbc.WritePort(Data, 0x04);
            kbc.WritePort(Status, 0xAA);
            kbc.ReadPort(Data);
            Assert.That(kbc.ReadPort(Status) & StatusSys, Is.EqualTo(StatusSys), "nor clear it");
        }

        /// <summary>
        /// Commands 00-1F read RAM at (RAM 2B) + n (ROM 0559-0561); after self test 2B is 20,
        /// so 05 reads RAM 25, which self test sets to 01 (ROM 006F).
        /// </summary>
        [Test]
        public void Indirect_ram_read_uses_ram_2B_as_the_base()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xAA);
            kbc.ReadPort(Data);
            Assert.That(ReadCommand(kbc, 0x05), Is.EqualTo((byte)0x01));
            Assert.That(ReadCommand(kbc, 0x00), Is.EqualTo((byte)0x10), "00 = the command byte at 20");
        }

        /// <summary>
        /// Commands 40-5F write RAM at (RAM 2B) + n, the same way (ROM 0512).
        /// </summary>
        [Test]
        public void Indirect_ram_write_uses_ram_2B_as_the_base()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xAA);
            kbc.ReadPort(Data);
            kbc.WritePort(Status, 0x45);
            kbc.WritePort(Data, 0x5A);
            Assert.That(ReadCommand(kbc, 0x25), Is.EqualTo((byte)0x5A));
        }

        // ── The PS/2 controller commands (IBM 84F9735, "Keyboard/Auxiliary Device
        // Controller", pages 11-13). The IBM AT ROM ignores them; until 2026-11-10 this
        // model did too (a test here pinned that), and OS/2 Warp 3 sent D2 while it started.

        /// <summary>
        /// D2 puts the next data byte in the output buffer as if the keyboard sent it, with
        /// IRQ1 when command-byte bit 0 is set; the byte does not reach the keyboard.
        /// </summary>
        [Test]
        public void D2_places_the_next_byte_as_keyboard_data()
        {
            I8042Controller kbc = New();
            bool irq1 = false;
            kbc.OnKeyboardIrq += (bool asserted) => irq1 = asserted;
            kbc.WritePort(Status, 0x60);
            kbc.WritePort(Data, 0x01);     // command byte: keyboard interrupt on

            kbc.WritePort(Status, 0xD2);
            kbc.WritePort(Data, 0x55);     // not a keyboard command: the keyboard would answer FE

            byte status = kbc.ReadPort(Status);
            Assert.That(status & StatusObf, Is.EqualTo(StatusObf), "output buffer full");
            Assert.That(status & StatusAux, Is.EqualTo(0), "keyboard data, not auxiliary-device data");
            Assert.That(irq1, Is.True, "IRQ1 raised");
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0x55));
            Assert.That(Drain(kbc), Is.Empty, "the byte did not go to the keyboard");
        }

        /// <summary>
        /// D3 puts the next data byte in the output buffer as auxiliary-device data: status
        /// bit 5 set, IRQ12 when command-byte bit 1 is set, IRQ1 not raised.
        /// </summary>
        [Test]
        public void D3_places_the_next_byte_as_auxiliary_device_data()
        {
            I8042Controller kbc = New();
            bool irq1 = false;
            bool irq12 = false;
            kbc.OnKeyboardIrq += (bool asserted) => irq1 = asserted;
            kbc.OnAuxIrq += (bool asserted) => irq12 = asserted;
            kbc.WritePort(Status, 0x60);
            kbc.WritePort(Data, 0x03);     // command byte: both interrupts on

            kbc.WritePort(Status, 0xD3);
            kbc.WritePort(Data, 0x08);

            byte status = kbc.ReadPort(Status);
            Assert.That(status & (StatusObf | StatusAux), Is.EqualTo(StatusObf | StatusAux));
            Assert.That(irq12, Is.True, "IRQ12 raised");
            Assert.That(irq1, Is.False, "IRQ1 not raised for auxiliary-device data");
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0x08));
            Assert.That(irq12, Is.False, "reading the byte lowers IRQ12");
            Assert.That(kbc.ReadPort(Status) & StatusAux, Is.EqualTo(0));
        }

        /// <summary>
        /// D4 with no auxiliary device attached: the byte is never clocked out, a transmit
        /// time-out (status bit 6) with FE in the output buffer (84F9735 page 6).
        /// </summary>
        [Test]
        public void D4_with_no_auxiliary_device_times_out_with_FE()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xD4);
            kbc.WritePort(Data, 0xF2);     // Read Device Type, to the mouse

            byte status = kbc.ReadPort(Status);
            Assert.That(status & (StatusObf | StatusTimeout), Is.EqualTo(StatusObf | StatusTimeout));
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0xFE));
            Assert.That(Drain(kbc), Is.Empty, "the byte did not go to the keyboard");
        }

        /// <summary>
        /// A7 sets and A8 clears command-byte bit 5 (auxiliary interface disabled); A9 tests
        /// the auxiliary lines and answers 00, no error.
        /// </summary>
        [Test]
        public void A7_A8_switch_the_auxiliary_interface_and_A9_answers_no_error()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xA7);
            Assert.That(ReadCommand(kbc, 0x20) & 0x20, Is.EqualTo(0x20), "A7 sets bit 5");
            kbc.WritePort(Status, 0xA8);
            Assert.That(ReadCommand(kbc, 0x20) & 0x20, Is.EqualTo(0), "A8 clears bit 5");
            Assert.That(ReadCommand(kbc, 0xA9), Is.EqualTo((byte)0x00));
        }

        /// <summary>
        /// A4 answers F1 with no password and FA once A5 has loaded one (scan codes up to a
        /// 00 byte).
        /// </summary>
        [Test]
        public void A4_tells_whether_A5_loaded_a_password()
        {
            I8042Controller kbc = New();
            Assert.That(ReadCommand(kbc, 0xA4), Is.EqualTo((byte)0xF1));
            kbc.WritePort(Status, 0xA5);
            kbc.WritePort(Data, 0x1E);
            kbc.WritePort(Data, 0x30);
            kbc.WritePort(Data, 0x00);
            Assert.That(ReadCommand(kbc, 0xA4), Is.EqualTo((byte)0xFA));
        }

        /// <summary>
        /// A command written while D1 waits for its data byte aborts D1 and is handled as a
        /// command (ROM 05D7: "JF1 $0502").
        /// </summary>
        [Test]
        public void A_command_aborts_a_command_waiting_for_its_data()
        {
            I8042Controller kbc = New();
            byte before = kbc.OutputPort;
            kbc.WritePort(Status, 0xD1);
            kbc.WritePort(Status, 0xD0);   // read output port instead
            Assert.That(kbc.ReadPort(Data), Is.EqualTo(before));
            kbc.WritePort(Data, 0xEE);     // must now go to the keyboard, not the output port
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0xEE }));
            Assert.That(kbc.OutputPort, Is.EqualTo(before));
        }

        /// <summary>
        /// Pulse commands (ROM 05BC-05CB) set the pulsed bits HIGH afterwards, so pulsing bit 1
        /// switches A20 on even when it was off.
        /// </summary>
        [Test]
        public void Pulsing_bit_1_leaves_A20_on()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xD1);
            kbc.WritePort(Data, 0x01);
            Assert.That(kbc.A20Enabled, Is.False);
            kbc.WritePort(Status, 0xFD);
            Assert.That(kbc.A20Enabled, Is.True);
        }

        /// <summary>
        /// Pulse command FE pulses the CPU reset line once (ROM 05BC-05CB).
        /// </summary>
        [Test]
        public void Pulse_FE_resets_the_cpu_once()
        {
            I8042Controller kbc = New();
            int resets = 0;
            kbc.OnCpuReset += () => resets++;
            kbc.WritePort(Status, 0xFE);
            Assert.That(resets, Is.EqualTo(1));
            Assert.That(kbc.OutputPort & 0x01, Is.EqualTo(1), "the reset line ends high");
        }

        /// <summary>
        /// Read Test Inputs (ROM 05B2-05BA) builds its answer from 0: bits 2-7 are 0.
        /// </summary>
        [Test]
        public void Read_test_inputs_has_bits_2_to_7_clear()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xE0);
            Assert.That(kbc.ReadPort(Data) & 0xFC, Is.EqualTo(0));
        }

        /// <summary>
        /// The diagnostic dump (ROM 0612-0657) sends RAM 20-33, each byte as two hex-digit
        /// scan codes and a space (39); RAM 33 is the status word, C9 here (ROM 0628).
        /// </summary>
        [Test]
        public void Diagnostic_dump_sends_20_bytes_as_hex_scan_codes()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xAA);
            kbc.ReadPort(Data);
            kbc.WritePort(Status, 0xAC);
            List<byte> got = Drain(kbc);
            Assert.That(got.Count, Is.EqualTo(60));
            // RAM 20 = 10: '1' = 02, '0' = 0B, space = 39.
            Assert.That(got.GetRange(0, 3), Is.EqualTo(new byte[] { 0x02, 0x0B, 0x39 }));
            // RAM 33 = C9: 'C' = 2E, '9' = 0A.
            Assert.That(got.GetRange(57, 3), Is.EqualTo(new byte[] { 0x2E, 0x0A, 0x39 }));
        }

        /// <summary>
        /// Any byte the host writes stops the dump (ROM 062E-0630: "Host sending aborts
        /// dumping").
        /// </summary>
        [Test]
        public void A_host_write_stops_the_diagnostic_dump()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xAC);
            Assert.That(kbc.ReadPort(Data), Is.EqualTo((byte)0x0B), "first byte: high digit of RAM 20 = 00");
            kbc.WritePort(Status, 0x20);   // read command byte
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x00 }), "only the 20 answer, the dump has stopped");
        }

        /// <summary>
        /// C1 and C2 copy input-port bits into status bits 4-7 (ROM 05A5, 059B).
        /// </summary>
        [Test]
        public void Poll_commands_show_the_input_port_in_the_status()
        {
            I8042Controller kbc = New();
            kbc.InputPort = 0xA5;
            kbc.WritePort(Status, 0xC1);
            Assert.That(kbc.ReadPort(Status) & 0xF0, Is.EqualTo(0x50), "C1: low nibble");
            kbc.WritePort(Status, 0xC2);
            Assert.That(kbc.ReadPort(Status) & 0xF0, Is.EqualTo(0xA0), "C2: high nibble");
        }

        /// <summary>
        /// Every byte sent to the host raises IRQ1 when command-byte bit 0 is set, answers too
        /// (ROM 0048 EN FLAGS, 0542, 03DC).
        /// </summary>
        [Test]
        public void A_controller_answer_raises_irq1_when_enabled()
        {
            I8042Controller kbc = New();
            bool irq = false;
            kbc.OnKeyboardIrq += a => irq = a;
            kbc.WritePort(Status, 0x60);
            kbc.WritePort(Data, 0x01);
            kbc.WritePort(Status, 0x20);
            Assert.That(irq, Is.True);
        }

        /// <summary>
        /// Writing the command byte copies its bits 0-1 to output-port bits 4-5, the
        /// interrupt lines (ROM 0524-052A, 0542, 0546).
        /// </summary>
        [Test]
        public void Command_byte_bits_0_and_1_drive_output_port_bits_4_and_5()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0x60);
            kbc.WritePort(Data, 0x03);
            Assert.That(kbc.OutputPort & 0x30, Is.EqualTo(0x30));
            kbc.WritePort(Status, 0x60);
            kbc.WritePort(Data, 0x00);
            Assert.That(kbc.OutputPort & 0x30, Is.EqualTo(0));
        }

        // A fresh controller.
        private static I8042Controller New()
        {
            I8042Controller kbc = new I8042Controller(Data, "kbc");
            Drain(kbc);
            return kbc;
        }

        /// <summary>
        /// A byte written to port 60 for the keyboard clears command-byte bit 4 first (ROM
        /// 0204-0209: "ANL A,#$EF ... enable kbd in CMD BYTE"), so the keyboard's answer comes
        /// back even after AD, and the keyboard stays enabled afterwards: nothing between
        /// 0209 and the return to the main loop at 0230 sets bit 4 again.
        /// </summary>
        [Test]
        public void A_byte_for_the_keyboard_enables_the_keyboard_interface()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0xAE);
            kbc.WritePort(Status, 0xAD);   // keyboard interface off, as OS/2 does before a command

            kbc.WritePort(Data, 0xF2);     // Read ID: ACK, then AB 83

            List<byte> answer = Drain(kbc);
            Assert.That(answer, Is.EqualTo(new List<byte> { 0xFA, 0xAB, 0x83 }), "the answer comes back without an AE");
            Assert.That(ReadCommand(kbc, 0x20) & 0x10, Is.EqualTo(0), "ROM 0209: bit 4 stays clear");
        }

        // Send a one-byte controller command and return its answer.
        private static byte ReadCommand(I8042Controller kbc, byte command)
        {
            kbc.WritePort(Status, command);
            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(StatusObf), "command 0x" + command.ToString("X2") + " must answer");
            return kbc.ReadPort(Data);
        }

        // Read port 0x60 for as long as bytes keep arriving: each byte from the keyboard
        // crosses the line in 11 clocks after the last one was read (I8042Line).
        private static List<byte> Drain(I8042Controller kbc)
        {
            List<byte> codes = new List<byte>();
            int guard = 0;
            while (I8042Line.WaitForByte(kbc) && guard++ < 128)
                codes.Add(kbc.ReadPort(Data));
            return codes;
        }
    }
}
