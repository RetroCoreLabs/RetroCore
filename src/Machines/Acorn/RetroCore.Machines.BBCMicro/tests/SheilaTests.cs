//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.Chips.Motorola.ACIA.MC6850;
using RetroCore.Chips.Motorola.Video.MC6845;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Tests for the SHEILA I/O dispatcher: each $FE00-$FEFF sub-range routes to
    /// the correct constituent chip (CRTC, ACIA, system/user VIA, ROMSEL), and the
    /// ULA stubs latch their writes.
    /// </summary>
    [TestFixture]
    public class SheilaTests
    {
        private MC6845CRTC _crtc = null!;
        private MOS6522VIA _systemVia = null!;
        private MOS6522VIA _userVia = null!;
        private MC6850ACIA _acia = null!;
        private SidewaysRomBank _rom = null!;
        private BbcVideoUla _ula = null!;
        private Upd7002Adc _adc = null!;
        private Sheila _sheila = null!;

        [SetUp]
        public void SetUp()
        {
            _crtc = new MC6845CRTC(0xFE00, 8, CrtcVariant.HD6845);
            _systemVia = new MOS6522VIA("SystemVIA");
            _systemVia.SetAddressRange(0xFE40, 0xFE5F);
            _userVia = new MOS6522VIA("UserVIA");
            _userVia.SetAddressRange(0xFE60, 0xFE7F);
            _acia = new MC6850ACIA(0xFE08, 2, "ACIA");
            _rom = new SidewaysRomBank();
            _ula = new BbcVideoUla();
            _adc = Upd7002Adc.ForModelB();
            _sheila = new Sheila(_crtc, _systemVia, _userVia, _acia, _rom, _ula, _adc);
        }

        [Test]
        public void Geometry_CoversFE00ToFEFF()
        {
            Assert.That(_sheila.StartAddress, Is.EqualTo(0xFE00u));
            Assert.That(_sheila.EndAddress, Is.EqualTo(0xFEFFu));
            Assert.That(_sheila.IsMappedAddress(0xFE00), Is.True);
            Assert.That(_sheila.IsMappedAddress(0xFEFF), Is.True);
            Assert.That(_sheila.IsMappedAddress(0xFF00), Is.False);
        }

        [Test]
        public void RomSelWrite_SelectsSidewaysBank()
        {
            _sheila.WriteByte(0xFE30, 0x0A);
            Assert.That(_rom.ActiveBank, Is.EqualTo(0x0A));
            Assert.That(_sheila.RomSelValue, Is.EqualTo(0x0A));
            // The mirror across $FE30-$FE3F also hits ROMSEL.
            _sheila.WriteByte(0xFE3F, 0x03);
            Assert.That(_rom.ActiveBank, Is.EqualTo(0x03));
        }

        [Test]
        public void Crtc_RegisterRouting_ThroughA0()
        {
            // $FE00 = address register (select R14 = cursor high), $FE01 = data.
            _sheila.WriteByte(0xFE00, (byte)CrtcRegister.CursorAddressHigh);
            _sheila.WriteByte(0xFE01, 0x12);
            _sheila.WriteByte(0xFE00, (byte)CrtcRegister.CursorAddressLow);
            _sheila.WriteByte(0xFE01, 0x34);

            Assert.That(_crtc.CursorAddress, Is.EqualTo(0x1234));
            // Read the data register back via SHEILA.
            _sheila.WriteByte(0xFE00, (byte)CrtcRegister.CursorAddressLow);
            Assert.That(_sheila.ReadByte(0xFE01), Is.EqualTo(0x34));
        }

        [Test]
        public void SystemVia_RegisterRouting()
        {
            // DDRA (register 3) is read/write — round-trip it through $FE43.
            _sheila.WriteByte(0xFE43, 0xAA);
            Assert.That(_sheila.ReadByte(0xFE43), Is.EqualTo(0xAA));
            // Mirror at $FE53 hits the same VIA register.
            Assert.That(_sheila.ReadByte(0xFE53), Is.EqualTo(0xAA));
        }

        [Test]
        public void UserVia_RegisterRouting_IsIndependentOfSystemVia()
        {
            _sheila.WriteByte(0xFE43, 0xAA);   // system VIA DDRA
            _sheila.WriteByte(0xFE63, 0x55);   // user VIA DDRA
            Assert.That(_sheila.ReadByte(0xFE43), Is.EqualTo(0xAA));
            Assert.That(_sheila.ReadByte(0xFE63), Is.EqualTo(0x55));
        }

        [Test]
        public void Acia_DataWrite_RoutesToTransmit()
        {
            byte? sent = null;
            _acia.OnTransmitData += b => sent = b;
            _sheila.WriteByte(0xFE09, 0x41);   // ACIA transmit-data register (A0 = 1)
            Assert.That(sent, Is.EqualTo(0x41));
        }

        [Test]
        public void VideoUla_ControlWrite_RoutesToTheUla()
        {
            // $FE20 WRITE is the Video ULA control register; the write must reach the real
            // ULA chip (visible through the read-back latch property). On real hardware the
            // ULA is write-only — a READ of $FE20 is the Econet INTON strobe and returns $FE
            // (Service Manual, October 1985, IC39: one is write only, the other read only), so the control is not read back through the bus.
            _sheila.WriteByte(0xFE20, 0x9C);
            Assert.That(_ula.Control, Is.EqualTo(0x9C));
            Assert.That(_sheila.VideoUlaControl, Is.EqualTo(0x9C));
            Assert.That(_sheila.ReadByte(0xFE20), Is.EqualTo(0xFE), "a $FE20 read is Econet INTON, returns $FE");
            Assert.That(_sheila.EconetInterruptEnabled, Is.True, "the $FE20 read turned Econet INTON on");
        }

        [Test]
        public void VideoUla_PaletteWrite_RoutesToTheUla()
        {
            // $FE21 (odd, A0=1) is the palette register: high nibble = logical colour,
            // low nibble = flash + complemented physical colour. Logical 1 -> physical
            // red (1): write (1<<4) | (1 ^ 7) = 0x16, stored complemented as expected.
            _sheila.WriteByte(0xFE21, (byte)((1 << 4) | (1 ^ 7)));
            Assert.That(_ula.Argb(1), Is.EqualTo(0xFFFF0000u), "logical colour 1 should resolve to red");
        }

        [Test]
        public void Fdc_WithoutController_ReadsOpenBus()
        {
            Assert.That(_sheila.ReadByte(0xFE80), Is.EqualTo(0xFF));
        }

        [Test]
        public void Reset_ClearsSheilaOwnedLatches()
        {
            // SHEILA only resets its own stub latches (ROMSEL, serial ULA); the real
            // chips behind it (CRTC, VIAs, Video ULA) are reset by the machine, not
            // by SHEILA — so writing $FE20 then resetting SHEILA leaves the ULA alone.
            _sheila.WriteByte(0xFE30, 0x0F);
            _sheila.Reset();
            Assert.That(_sheila.RomSelValue, Is.EqualTo(0));

            // The Video ULA clears on its own Reset.
            _sheila.WriteByte(0xFE20, 0xFF);
            _ula.Reset();
            Assert.That(_ula.Control, Is.EqualTo(0));
        }
    }
}
