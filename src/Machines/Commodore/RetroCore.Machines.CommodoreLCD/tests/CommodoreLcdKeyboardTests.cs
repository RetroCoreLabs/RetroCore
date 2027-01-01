//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Chips.MOS.VIA.MOS6522;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Deterministic validation of the keyboard scan path: a pressed key, selected on VIA0 port A and
    /// latched by an SL pulse, clocks back through the VIA shift register as the bit the KERNAL expects.
    /// Drives the VIA exactly as the scan routine does, independent of full boot.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdKeyboardTests
    {
        // VIA0 register addresses.
        private const uint Rb = 0xF800;   // port B (SL on bit 0)
        private const uint Ra = 0xF801;   // port A (row select)
        private const uint Sr = 0xF80A;   // shift register
        private const uint Acr = 0xF80B;  // SRC = 010 → shift-in under PHI2
        private const uint Ifr = 0xF80D;  // flags, bit 2 = the shift register has eight bits

        private static MOS6522VIA NewVia()
        {
            MOS6522VIA via = new MOS6522VIA("VIA0");
            via.SetAddressRange(0xF800, 0xF87F);
            return via;
        }

        // Pulse the SL line (port B bit 0) low→high to latch a keyboard snapshot.
        private static void PulseSl(MOS6522VIA via)
        {
            via.WriteByte(Rb, 0x00);
            via.WriteByte(Rb, 0x01);
        }

        // Read one 8-bit row through the SR: write SR to start the shift, wait for the flag, read it back.
        private static byte ReadShift(MOS6522VIA via)
        {
            via.WriteByte(Sr, 0x00); // start the shift-in sequence
            for (int i = 0; i < 20 && (via.PeekByte(Ifr) & 0x04) == 0; i++) via.Tick();
            return via.ReadByte(Sr);
        }

        // Drain the 10 cold-start force-format snapshots so the matrix reads cleanly.
        private static void DrainForceFormat(MOS6522VIA via)
        {
            for (int i = 0; i < 11; i++) PulseSl(via);
        }

        [Test]
        public void PressedKey_ClocksBackThroughShiftRegister()
        {
            MOS6522VIA via = NewVia();
            CommodoreLcdKeyboard kb = new CommodoreLcdKeyboard(via);
            kb.Reset();

            via.WriteByte(Acr, 0x08); // shift-in under PHI2
            DrainForceFormat(via);

            // 'L' is matrix row 2, column bit 5. Select row 2 (active low → clear bit 2).
            kb.KeyDown(HostKey.L);
            via.WriteByte(Ra, 0xFB);  // row 2 selected
            PulseSl(via);             // latch the snapshot

            byte rowByte = ReadShift(via);

            // The KERNAL sees a 1 for the pressed key: row 2 bit 5 → 0x20.
            Assert.That(rowByte & 0x20, Is.EqualTo(0x20), "Pressed key L (row2/bit5) must read back as set.");
        }

        [Test]
        public void UnpressedRow_ReadsAllZero()
        {
            MOS6522VIA via = NewVia();
            CommodoreLcdKeyboard kb = new CommodoreLcdKeyboard(via);
            kb.Reset();

            via.WriteByte(Acr, 0x08);
            DrainForceFormat(via);

            via.WriteByte(Ra, 0xFB);  // select row 2, nothing pressed
            PulseSl(via);

            byte rowByte = ReadShift(via);
            Assert.That(rowByte, Is.EqualTo(0x00), "No key down → no bits set.");
        }

        [Test]
        public void ColdStart_ForcesFormatCombo_OnFirstSnapshots()
        {
            MOS6522VIA via = NewVia();
            CommodoreLcdKeyboard kb = new CommodoreLcdKeyboard(via);
            kb.Reset();

            via.WriteByte(Acr, 0x08);

            // First snapshot must present the special byte with STOP+SHIFT+CBM held (~0x15 = 0xEA),
            // regardless of row select — this is the no-NVRAM clean-init request.
            via.WriteByte(Ra, 0xFF);  // no rows selected → high byte all ones
            PulseSl(via);

            // The special byte is the LOW half of the 16-bit shift; clock 8 bits (high) then 8 (low).
            ReadShift(via);                 // discard the high (row) byte
            byte specialByte = ReadShift(via);

            // CB2 inverts: pressed (cleared) bits read back as 1. 0xEA cleared bits 0/2/4 → 0x15 set.
            Assert.That(specialByte & 0x15, Is.EqualTo(0x15), "Cold start must report STOP+SHIFT+CBM held.");
        }

        [Test]
        public void KeyUp_ClearsTheBit()
        {
            MOS6522VIA via = NewVia();
            CommodoreLcdKeyboard kb = new CommodoreLcdKeyboard(via);
            kb.Reset();
            via.WriteByte(Acr, 0x08);
            DrainForceFormat(via);

            kb.KeyDown(HostKey.L);
            kb.ForceKeyUp(HostKey.L); // immediate release (KeyUp defers one scan to not miss fast presses)
            via.WriteByte(Ra, 0xFB);
            PulseSl(via);

            byte rowByte = ReadShift(via);
            Assert.That(rowByte & 0x20, Is.EqualTo(0x00), "Released key must not read back.");
        }
    }
}
