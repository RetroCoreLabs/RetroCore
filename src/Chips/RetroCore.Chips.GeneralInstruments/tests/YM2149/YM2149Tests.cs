//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.GeneralInstruments.YM2149;
using NUnit.Framework;

namespace RetroCore.Chips.GeneralInstruments.Tests.YM2149
{
    /// <summary>
    /// Tests for the Yamaha YM2149 PSG memory-mapped wrapper — IMemoryDevice
    /// bounds, address-latch + data write semantics, register round-trip,
    /// Port A / Port B write events (the Atari ST's floppy + parallel control
    /// path).
    /// </summary>
    [TestFixture]
    public class YM2149Tests
    {
        private const uint BaseAddress = 0xFF8800;
        private const uint Length = 4;
        private const uint AddressPort = BaseAddress + 0;
        private const uint DataPort = BaseAddress + 2;

        private global::RetroCore.Chips.GeneralInstruments.YM2149.YM2149 _psg = null!;

        [SetUp]
        public void SetUp()
        {
            _psg = new global::RetroCore.Chips.GeneralInstruments.YM2149.YM2149(BaseAddress, Length, "TestPSG");
            _psg.Reset();
        }

        // ── IMemoryDevice contract ──────────────────────────────────────────

        [Test]
        public void IMemoryDevice_Bounds_AreCorrect()
        {
            Assert.That(_psg.StartAddress, Is.EqualTo(BaseAddress));
            Assert.That(_psg.EndAddress, Is.EqualTo(BaseAddress + Length - 1));
            Assert.That(_psg.Size, Is.EqualTo(Length));
            Assert.That(_psg.IsMappedAddress(BaseAddress), Is.True);
            Assert.That(_psg.IsMappedAddress(BaseAddress + Length - 1), Is.True);
            Assert.That(_psg.IsMappedAddress(BaseAddress + Length), Is.False);
        }

        // ── Reset state ─────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsAllRegisters_ExceptPortADefaultsToFF()
        {
            _psg.WriteByte(AddressPort, 0);
            _psg.WriteByte(DataPort, 0xAB);   // R0 = 0xAB

            _psg.Reset();

            for (int i = 0; i < 14; i++)
                Assert.That(_psg.GetRegister(i), Is.EqualTo((byte)0), $"R{i} should reset to 0.");
            Assert.That(_psg.GetRegister(14), Is.EqualTo((byte)0xFF),
                "Port A defaults to 0xFF — all drives deselected (active-low) on Atari ST.");
            Assert.That(_psg.GetRegister(15), Is.EqualTo((byte)0));
        }

        // ── Address latch + data write ─────────────────────────────────────

        [Test]
        public void AddressLatch_LowNibbleOnly_IsLatched()
        {
            _psg.WriteByte(AddressPort, 0xF0);   // upper nibble must be ignored
            _psg.WriteByte(DataPort, 0x42);
            // Latch should be 0 (0xF0 & 0x0F), so R0 = 0x42.
            Assert.That(_psg.GetRegister(0), Is.EqualTo((byte)0x42));
        }

        [Test]
        public void Write_ToDataPort_StoresInSelectedRegister()
        {
            // Write five different registers in sequence; verify each round-trips.
            byte[] regs = { 5, 7, 9, 11, 13 };
            byte[] vals = { 0x10, 0x20, 0x30, 0x40, 0x50 };
            for (int i = 0; i < regs.Length; i++)
            {
                _psg.WriteByte(AddressPort, regs[i]);
                _psg.WriteByte(DataPort, vals[i]);
            }
            for (int i = 0; i < regs.Length; i++)
                Assert.That(_psg.GetRegister(regs[i]), Is.EqualTo(vals[i]));
        }

        [Test]
        public void Read_AnyOffset_ReturnsSelectedRegister()
        {
            _psg.WriteByte(AddressPort, 7);
            _psg.WriteByte(DataPort, 0x3F);

            // Reads from any mapped address return R7 (chip ignores read-side offset).
            Assert.That(_psg.ReadByte(BaseAddress + 0), Is.EqualTo((byte)0x3F));
            Assert.That(_psg.ReadByte(BaseAddress + 2), Is.EqualTo((byte)0x3F));
        }

        // ── Port A / Port B write events ──────────────────────────────────

        [Test]
        public void WriteToR14_FiresOnPortAWrite()
        {
            byte? captured = null;
            _psg.OnPortAWrite += b => captured = b;

            _psg.WriteByte(AddressPort, 14);
            _psg.WriteByte(DataPort, 0xC3);

            Assert.That(captured, Is.EqualTo((byte)0xC3));
            Assert.That(_psg.PortA, Is.EqualTo((byte)0xC3));
        }

        [Test]
        public void WriteToR15_FiresOnPortBWrite()
        {
            byte? captured = null;
            _psg.OnPortBWrite += b => captured = b;

            _psg.WriteByte(AddressPort, 15);
            _psg.WriteByte(DataPort, 0x77);

            Assert.That(captured, Is.EqualTo((byte)0x77));
            Assert.That(_psg.PortB, Is.EqualTo((byte)0x77));
        }

        /// <summary>
        /// A write to the mixer (R7) reports its value, since bits 6 and 7 set the two ports as
        /// inputs or outputs; a write to another register does not.
        /// </summary>
        [Test]
        public void WriteToR7_FiresOnMixerWrite_OtherRegistersDoNot()
        {
            int fires = 0;
            byte captured = 0;
            _psg.OnMixerWrite += b => { fires++; captured = b; };

            _psg.WriteByte(AddressPort, 6);
            _psg.WriteByte(DataPort, 0x1F);
            Assert.That(fires, Is.EqualTo(0));

            _psg.WriteByte(AddressPort, 7);
            _psg.WriteByte(DataPort, 0xC0);
            Assert.That(fires, Is.EqualTo(1));
            Assert.That(captured, Is.EqualTo((byte)0xC0));
        }

        [Test]
        public void NonPortRegisterWrite_DoesNotFirePortEvents()
        {
            int aFires = 0, bFires = 0;
            _psg.OnPortAWrite += _ => aFires++;
            _psg.OnPortBWrite += _ => bFires++;

            // Write to a tone-period register.
            _psg.WriteByte(AddressPort, 0);
            _psg.WriteByte(DataPort, 0x10);

            Assert.That(aFires, Is.EqualTo(0));
            Assert.That(bFires, Is.EqualTo(0));
        }

        // ── GetRegister out-of-range guard ─────────────────────────────────

        [Test]
        [TestCase(-1)]
        [TestCase(16)]
        [TestCase(99)]
        public void GetRegister_OutOfRange_ReturnsZero(int index)
        {
            Assert.That(_psg.GetRegister(index), Is.EqualTo((byte)0));
        }

        // ── A1-only mirror decode (Atari ST $FF8800-$FF88FF) ────────────────

        /// <summary>
        /// On the Atari ST the glue decodes only address line A1 for the PSG, so the
        /// register-select and data ports mirror every 4 bytes across the whole
        /// $FF8800-$FF88FF sound window. A write to a mirror of the select port
        /// (e.g. $FF8804) must latch the register exactly like $FF8800, and a write to
        /// a mirror of the data port (e.g. $FF8806) must write the selected register
        /// exactly like $FF8802. This is the decode some games rely on — Monkey Island
        /// pokes the PSG through $FF8804, which used to bus-error and panic the machine.
        /// </summary>
        [Test]
        public void MirrorAddresses_DecodeOnA1Only_LikeRealStGlue()
        {
            // Map the chip across the full ST sound window so the mirrors are in range.
            var psg = new global::RetroCore.Chips.GeneralInstruments.YM2149.YM2149(
                0xFF8800, 0x100, "MirrorPSG");
            psg.Reset();

            // Select R7 (mixer) via the mirror at $FF8804, write data via $FF8806.
            psg.WriteByte(0xFF8804, 7);      // A1 = 0 → register-select latch
            psg.WriteByte(0xFF8806, 0x3F);   // A1 = 1 → data to selected register
            Assert.That(psg.GetRegister(7), Is.EqualTo((byte)0x3F),
                "write through the $FF8804/$FF8806 mirror must reach R7");

            // A higher mirror near the top of the window must behave identically.
            psg.WriteByte(0xFF88FC, 0);      // select R0 via mirror
            psg.WriteByte(0xFF88FE, 0xC4);   // data via mirror
            Assert.That(psg.GetRegister(0), Is.EqualTo((byte)0xC4),
                "write through the $FF88FC/$FF88FE mirror must reach R0");
        }

        /// <summary>
        /// The data port is selected by A1 = 1 regardless of A0, so a write to an odd
        /// data-port address ($FF8803, a mirror of $FF8802) still writes the selected
        /// register. This guards the "A1 only, A0 ignored" decode.
        /// </summary>
        [Test]
        public void DataPort_DecodesOnA1_IgnoringA0()
        {
            var psg = new global::RetroCore.Chips.GeneralInstruments.YM2149.YM2149(
                0xFF8800, 0x100, "A0PSG");
            psg.Reset();

            psg.WriteByte(0xFF8800, 1);      // select R1
            psg.WriteByte(0xFF8803, 0x0A);   // A1 = 1 (A0 = 1) → still the data port
            Assert.That(psg.GetRegister(1), Is.EqualTo((byte)0x0A));
        }
    }
}
