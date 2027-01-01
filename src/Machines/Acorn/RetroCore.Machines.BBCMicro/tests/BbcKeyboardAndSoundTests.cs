//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Tests for the BBC keyboard matrix + the system-VIA addressed-read wiring and
    /// the addressable-latch sound path.
    /// </summary>
    [TestFixture]
    public class BbcKeyboardAndSoundTests
    {
        // 6522 register offsets relative to the system VIA base ($FE40).
        private const uint Orb = 0xFE40;   // reg 0
        private const uint Ora = 0xFE41;   // reg 1
        private const uint Ddrb = 0xFE42;  // reg 2
        private const uint Ddra = 0xFE43;  // reg 3

        // ── Matrix layout (Advanced User Guide, internal key numbers) ────────────

        [Test]
        public void Matrix_KeyDownAndUp_MarkTheAddressedCell()
        {
            BbcKeyboardMatrix kb = new BbcKeyboardMatrix();

            // 'A' is column 1, row 4. ReadSpecificKeyboardRow returns inverted bits
            // (pressed = 0), so column 1's bit clears when A is down.
            Assert.That((kb.ReadSpecificKeyboardRow(4) & (1 << 1)), Is.Not.EqualTo(0), "A not pressed initially");
            kb.KeyDown(HostKey.A);
            Assert.That((kb.ReadSpecificKeyboardRow(4) & (1 << 1)), Is.EqualTo(0), "A pressed");
            kb.KeyUp(HostKey.A);
            Assert.That((kb.ReadSpecificKeyboardRow(4) & (1 << 1)), Is.Not.EqualTo(0), "A released");
        }

        [Test]
        public void Matrix_ReturnAndSpace_AreAtTheDocumentedCells()
        {
            BbcKeyboardMatrix kb = new BbcKeyboardMatrix();
            kb.KeyDown(HostKey.Return);   // column 9, row 4
            kb.KeyDown(HostKey.Space);    // column 2, row 6
            Assert.That((kb.ReadSpecificKeyboardRow(4) & (1 << 9)), Is.EqualTo(0), "RETURN at col9,row4");
            Assert.That((kb.ReadSpecificKeyboardRow(6) & (1 << 2)), Is.EqualTo(0), "SPACE at col2,row6");
        }

        [Test]
        public void QueueChar_EnqueuesForTyping()
        {
            BbcKeyboardMatrix kb = new BbcKeyboardMatrix();
            kb.QueueChar('H');
            kb.QueueChar('I');
            Assert.That(kb.QueuedCount, Is.GreaterThan(0));
        }

        // ── End-to-end addressed read through the system VIA ─────────────────────

        [Test]
        public void Machine_AddressedRead_PresentsKeyStateOnPA7()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            IInputMachine input = m;

            // CPU drives PA0-6 (column/row out), reads PA7 (key state in).
            m.SystemVia.WriteByte(Ddra, 0x7F);

            input.KeyDown(HostKey.A);                 // A = column 1, row 4
            m.SystemVia.WriteByte(Ora, (4 << 4) | 1); // address (row 4, col 1)
            byte pressed = m.SystemVia.ReadByte(Ora);
            Assert.That(pressed & 0x80, Is.EqualTo(0x80), "PA7 high → addressed key is down");

            input.KeyUp(HostKey.A);
            // A physical key-up is a deferred ("momentary") release: it is committed on
            // the next keyboard scan, which the machine drives once per frame (a rate
            // chosen for the emulator) — not on the VIA Port A access, which now PEEKs the
            // matrix so the CA2-interrupt scan cannot burn the queued-key budget.
            // Advance two scans so the release is observed and committed, then re-address.
            m.Keyboard.NotifyScanned();
            m.Keyboard.NotifyScanned();
            m.SystemVia.WriteByte(Ora, 0x00);
            m.SystemVia.WriteByte(Ora, (4 << 4) | 1);
            byte released = m.SystemVia.ReadByte(Ora);
            Assert.That(released & 0x80, Is.EqualTo(0x00), "PA7 low → addressed key is up");
        }

        [Test]
        public void Machine_Column9Key_ReleasesAfterKeyUp()
        {
            // RETURN is at matrix column 9. The momentary-release pass must cover
            // columns 8-9 (not just 0-7) or a physical col-9 key never releases and
            // stays DOWN — RETURN held = endless new-line loop.
            BBCMicroMachine m = new BBCMicroMachine();
            IInputMachine input = m;
            m.SystemVia.WriteByte(Ddra, 0x7F);

            input.KeyDown(HostKey.Return);             // RETURN = col 9, row 4
            m.SystemVia.WriteByte(Ora, (4 << 4) | 9);  // address (row 4, col 9)
            Assert.That(m.SystemVia.ReadByte(Ora) & 0x80, Is.EqualTo(0x80), "RETURN down → PA7 high");

            input.KeyUp(HostKey.Return);
            m.Keyboard.NotifyScanned();                // commit the deferred release
            m.Keyboard.NotifyScanned();
            m.SystemVia.WriteByte(Ora, 0x00);
            m.SystemVia.WriteByte(Ora, (4 << 4) | 9);
            Assert.That(m.SystemVia.ReadByte(Ora) & 0x80, Is.EqualTo(0x00),
                "RETURN must release after key-up + scan — col-9 keys must not stick");
        }

        [Test]
        public void Machine_AddressingAnUnpressedKey_ReadsPA7Low()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            IInputMachine input = m;
            m.SystemVia.WriteByte(Ddra, 0x7F);

            input.KeyDown(HostKey.A);                 // col 1, row 4
            m.SystemVia.WriteByte(Ora, (6 << 4) | 2); // address a DIFFERENT cell (row 6, col 2)
            byte pa = m.SystemVia.ReadByte(Ora);
            Assert.That(pa & 0x80, Is.EqualTo(0x00));
        }

        // ── Sound: addressable-latch /WE strobe latches Port A into the PSG ──────

        [Test]
        public void Sound_AddressableLatchStrobe_WritesThePsg()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            m.SystemVia.WriteByte(Ddra, 0xFF);   // PA all output (sound data bus)
            m.SystemVia.WriteByte(Ddrb, 0xFF);   // PB all output (addressable latch)

            // Program SN76489 tone-0 period 0x1AB through the BBC's write sequence:
            // put a byte on PA, then pulse the sound chip /WE (latch address 0) low.
            WriteSound(m, 0x80 | 0x0B);          // latch tone-0, low nibble 0xB
            WriteSound(m, 0x1A);                 // data byte, high 6 bits → 0x1AB

            Assert.That(m.Sound.GetTonePeriod(0), Is.EqualTo(0x1AB));
        }

        /// <summary>Put <paramref name="value"/> on Port A and pulse the sound chip /WE (addressable latch 0) high→low.</summary>
        private static void WriteSound(BBCMicroMachine m, int value)
        {
            m.SystemVia.WriteByte(Ora, (byte)value);
            m.SystemVia.WriteByte(Orb, 0x08);   // latch addr 0, data 1 → /WE high
            m.SystemVia.WriteByte(Orb, 0x00);   // latch addr 0, data 0 → /WE falling edge → PSG latches PA
        }
    }
}
