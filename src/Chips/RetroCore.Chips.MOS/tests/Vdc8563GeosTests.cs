//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VDC;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The MOS 8563 VDC driven the way GEOS 128 drives it: the same register
    /// values, in the same order, through the same two ports, and then exact
    /// pixels and colours read off the rendered frame.
    /// </summary>
    /// <remarks>
    /// Every register value and access sequence here is copied from the GEOS 128
    /// kernal source (the reverse engineered Berkeley Softworks source, files named
    /// relative to its root). The list of what GEOS uses, with line numbers, is in
    /// <c>src/Video/VDC/GEOS128-VDC-NOTES.md</c> of the chip project.
    ///
    ///  - Register access with a wait on status bit 7: <c>kernal/c128/vdc_base.s</c>.
    ///  - Start-up table: <c>kernal/c128/vdc_init.s</c> (<c>VDC_IniTbl</c>).
    ///  - The five colour mode tables and the routine that writes them:
    ///    <c>kernal/c128/vdc.s</c> (<c>_SetColorMode</c>, <c>ColorModeTab0..4</c>).
    ///  - One byte to video RAM, a run of equal bytes, one byte back:
    ///    <c>kernal/c128/vdc.s</c> (<c>StaFBuff_0</c>, <c>VDCFillr4LA</c>, <c>LF52D</c>).
    ///  - The two start-up values written to registers 26 and 24:
    ///    <c>kernal/init/init2.s</c> (<c>scr80colors = $E0</c>, <c>scr80polar = $40</c>).
    ///
    /// No ROM and no GEOS code is needed to run these tests.
    /// </remarks>
    [TestFixture]
    public class Vdc8563GeosTests
    {
        private const uint AddrReg = 0xD600;
        private const uint DataReg = 0xD601;

        // kernal/init/init2.s: LoadB scr80colors, $E0 / LoadB scr80polar, $40.
        private const byte Scr80Colors = 0xE0;   // register 26: foreground 14, background 0
        private const byte Scr80Polar = 0x40;    // register 24: reverse screen on, fill (not copy)

        // A GEOS wait loop ("bit vdcreg / bpl") that never ends would hang the real
        // machine. The test gives up after this many reads of the status port instead.
        private const int MaxStatusPolls = 8;

        // RGBI colour numbers used below (index into VdcPalette.Colors).
        private const int Black = 0;
        private const int LightGreen = 5;
        private const int LightMagenta = 11;
        private const int LightGrey = 14;

        // kernal/c128/vdc_init.s VDC_IniTbl: one byte per register 0..36, $FF = leave alone.
        private static readonly byte[] s_geosInitTable =
        {
            0x7E, 0x50, 0x66, 0x49, 0xFF, 0xE0, 0xFF, 0x20, 0xFC, 0xFF, 0xA0, 0xE7, 0x00, 0x00, 0x00, 0x00,
            0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x78, 0xE8, 0xFF, 0xFF, 0xFF, 0x00, 0xFF, 0xF8, 0xFF, 0xFF,
            0xFF, 0xFF, 0x7D, 0x64, 0xFF,
        };

        // kernal/c128/vdc.s ColorModeTab0..4: pairs of (register, value), end mark $FF.
        private static readonly byte[][] s_geosColorModeTables =
        {
            // Mode 0: 640x200, one colour pair for the whole screen (register 26).
            new byte[] { 0x04, 0x20, 0x06, 0x19, 0x07, 0x1C, 0x09, 0xE7, 0x14, 0x38, 0x15, 0x80, 0x19, 0x87, 0x24, 0xF5, 0xFF },
            // Mode 1: 640x176, colour cells 8x8, colours at $3880 (fits 16 KB video RAM).
            new byte[] { 0x04, 0x20, 0x06, 0x16, 0x07, 0x1C, 0x09, 0xE7, 0x14, 0x38, 0x15, 0x80, 0x19, 0xC0, 0x24, 0xF5, 0xFF },
            // Mode 2: 640x200, colour cells 8x8, colours at $4000 (needs 64 KB video RAM).
            new byte[] { 0x04, 0x20, 0x06, 0x19, 0x07, 0x1C, 0x09, 0xE7, 0x14, 0x40, 0x15, 0x00, 0x19, 0xC0, 0x24, 0xF5, 0xFF },
            // Mode 3: 640x200, colour cells 8x4.
            new byte[] { 0x04, 0x40, 0x06, 0x32, 0x07, 0x38, 0x09, 0xE3, 0x14, 0x40, 0x15, 0x00, 0x19, 0xC0, 0x24, 0xF4, 0xFF },
            // Mode 4: 640x200, colour cells 8x2.
            new byte[] { 0x04, 0x80, 0x06, 0x64, 0x07, 0x70, 0x09, 0xE1, 0x14, 0x40, 0x15, 0x00, 0x19, 0xC0, 0x24, 0xF2, 0xFF },
        };

        // ── GEOS routines, step for step ──

        // "bit vdcreg / bpl @1": read the status port until bit 7 is set.
        private static void WaitReady(MOS8563 vdc)
        {
            for (int i = 0; i < MaxStatusPolls; i++)
            {
                if ((vdc.Read(AddrReg) & 0x80) != 0)
                {
                    return;
                }
            }
            Assert.Fail("status bit 7 (ready) never came on: the GEOS wait loop would hang");
        }

        // kernal/c128/vdc_base.s SetVDCRegister.
        private static void SetVdcRegister(MOS8563 vdc, int register, byte value)
        {
            vdc.Write(AddrReg, (byte)register);
            WaitReady(vdc);
            vdc.Write(DataReg, value);
        }

        // kernal/c128/vdc_base.s GetVDCRegister.
        private static byte GetVdcRegister(MOS8563 vdc, int register)
        {
            vdc.Write(AddrReg, (byte)register);
            WaitReady(vdc);
            return vdc.Read(DataReg);
        }

        // kernal/c128/vdc_init.s InitVDC: from register 36 down to 0, write the table
        // value unless it is $FF or the register already reads back as that value.
        private static void InitVdc(MOS8563 vdc)
        {
            for (int register = s_geosInitTable.Length - 1; register >= 0; register--)
            {
                byte wanted = s_geosInitTable[register];
                if (GetVdcRegister(vdc, register) == wanted || wanted == 0xFF)
                {
                    continue;
                }
                SetVdcRegister(vdc, register, wanted);
            }
        }

        // kernal/c128/vdc.s _SetColorMode (the part taken when graphMode says 80 columns).
        private static void SetColorMode(MOS8563 vdc, int mode)
        {
            byte[] table = s_geosColorModeTables[mode];
            for (int i = 0; table[i] != 0xFF; i += 2)
            {
                int register = table[i];
                byte value = table[i + 1];
                // "cpx #$19 ... lda vdcreg / and #$07 / beq": on a chip whose version bits are
                // not 0, GEOS sets the three low bits of the register 25 value.
                if (register == 0x19 && (vdc.Read(AddrReg) & 0x07) != 0)
                {
                    value |= 0x07;
                }
                if (GetVdcRegister(vdc, register) != value)
                {
                    SetVdcRegister(vdc, register, value);
                }
            }

            // Register 28 bit 4 (64 KB addressing) on for modes 2, 3 and 4, off for 0 and 1.
            byte ramType = (byte)(GetVdcRegister(vdc, 28) & 0xEF);
            if (mode >= 2)
            {
                ramType |= 0x10;
            }
            SetVdcRegister(vdc, 28, ramType);
            SetVdcRegister(vdc, 26, Scr80Colors);
            SetVdcRegister(vdc, 24, Scr80Polar);
        }

        // kernal/hw/hw1b.s _DoFirstInitIO: InitVDC, then SetColorMode with the wanted mode.
        // Version 1: GEOS writes $87 to register 25 in mode 0 whatever the version, and 7 is the value
        // for a picture at rest on version 1 only (Programmer's Reference Guide, page 331).
        private static MOS8563 StartGeosScreen(int mode, int vramSize = 16384, byte version = 1)
        {
            MOS8563 vdc = new MOS8563(vramSize: vramSize, version: version);
            vdc.Reset();
            InitVdc(vdc);
            SetColorMode(vdc, mode);
            return vdc;
        }

        // kernal/c128/vdc.s StaFBuff_0: registers 18 and 19 get the address, register 31 the byte.
        private static void StoreByte(MOS8563 vdc, int address, byte value)
        {
            SetVdcRegister(vdc, 0x12, (byte)(address >> 8));
            SetVdcRegister(vdc, 0x13, (byte)(address & 0xFF));
            SetVdcRegister(vdc, 0x1F, value);
        }

        // kernal/c128/vdc.s LF52D with the "lda vdcdata" opcode: address, then read register 31.
        private static byte LoadByte(MOS8563 vdc, int address)
        {
            SetVdcRegister(vdc, 0x12, (byte)(address >> 8));
            SetVdcRegister(vdc, 0x13, (byte)(address & 0xFF));
            return GetVdcRegister(vdc, 0x1F);
        }

        // kernal/c128/vdc.s VDCFillr4LA: store one byte, then (if more are wanted) write
        // the count minus one to register 30, which repeats the byte that many times.
        private static void FillBytes(MOS8563 vdc, int address, byte value, int count)
        {
            StoreByte(vdc, address, value);
            int more = (count - 1) & 0xFF;
            if (more != 0)
            {
                SetVdcRegister(vdc, 30, (byte)more);
            }
        }

        // ── Frame helpers ──

        private static uint Pixel(MOS8563 vdc, int x, int y)
        {
            uint[]? frame = vdc.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null);
            return frame![(y * vdc.Capabilities.Width) + x];
        }

        private static void AssertFrameSize(MOS8563 vdc, int width, int height)
        {
            uint[]? frame = vdc.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null);
            Assert.That(vdc.Capabilities.Width, Is.EqualTo(width), "frame width");
            Assert.That(vdc.Capabilities.Height, Is.EqualTo(height), "frame height");
            Assert.That(frame!.Length, Is.EqualTo(width * height), "frame buffer length");
        }

        // ── Status port and register read-back ──

        /// <summary>
        /// GEOS waits on status bit 7 before every access to the data port. The bit is
        /// on at the first read after a register select, after a write to video RAM and
        /// after a fill, so none of the GEOS wait loops spins.
        /// </summary>
        [Test]
        public void Status_ReadyOnFirstPoll_AfterSelectDataWriteAndFill()
        {
            MOS8563 vdc = StartGeosScreen(0);

            vdc.Write(AddrReg, 0x12);
            Assert.That(vdc.Read(AddrReg) & 0x80, Is.EqualTo(0x80), "after selecting register 18");
            vdc.Write(DataReg, 0x00);
            vdc.Write(AddrReg, 0x1F);
            vdc.Write(DataReg, 0xAA);
            Assert.That(vdc.Read(AddrReg) & 0x80, Is.EqualTo(0x80), "after a write to video RAM");
            vdc.Write(AddrReg, 30);
            vdc.Write(DataReg, 0x00);   // fill 256 bytes
            Assert.That(vdc.Read(AddrReg) & 0x80, Is.EqualTo(0x80), "after a block fill");
        }

        /// <summary>
        /// GEOS reads the version in status bits 0-2 and, when it is not 0, sets the low
        /// three bits of register 25 (kernal/c128/vdc.s lines 56-63). Version 0 keeps the
        /// table value $C0, version 1 and 2 get $C7.
        /// </summary>
        /// <param name="version">Chip version given to the constructor.</param>
        /// <param name="expectedRegister25">Register 25 as GEOS leaves it in colour mode 1.</param>
        [TestCase(0, 0xC0)]
        [TestCase(1, 0xC7)]
        [TestCase(2, 0xC7)]
        public void Status_VersionBits_DecideGeosRegister25(int version, int expectedRegister25)
        {
            MOS8563 vdc = StartGeosScreen(1, version: (byte)version);

            Assert.That(vdc.Read(AddrReg) & 0x07, Is.EqualTo(version), "version in status bits 0-2");
            Assert.That(GetVdcRegister(vdc, 25), Is.EqualTo(expectedRegister25));
        }

        /// <summary>
        /// Bits a register does not have read back as 1. GEOS knows this: its tables
        /// hold the value as it reads back ($E0 for register 5, $E7 for register 9,
        /// $F5 for register 36) so that its "already set?" compare matches. A value
        /// written with those bits clear must still read back with them set.
        /// </summary>
        /// <param name="register">Register number.</param>
        /// <param name="written">Value written.</param>
        /// <param name="readBack">Value expected on read.</param>
        [TestCase(5, 0x00, 0xE0)]
        [TestCase(8, 0x00, 0xFC)]
        [TestCase(9, 0x07, 0xE7)]
        [TestCase(10, 0x20, 0xA0)]
        [TestCase(11, 0x07, 0xE7)]
        [TestCase(23, 0x08, 0xE8)]
        [TestCase(28, 0x20, 0x2F)]
        [TestCase(29, 0x18, 0xF8)]
        [TestCase(36, 0x05, 0xF5)]
        [TestCase(1, 0x50, 0x50)]
        [TestCase(26, 0x1B, 0x1B)]
        public void Registers_UnusedBitsReadBackAsOne(int register, int written, int readBack)
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();

            SetVdcRegister(vdc, register, (byte)written);

            Assert.That(GetVdcRegister(vdc, register), Is.EqualTo(readBack));
        }

        /// <summary>
        /// After GEOS start-up every register GEOS set reads back as the table value, so
        /// a second run of the same start-up writes nothing (that is what its compare is for).
        /// </summary>
        [Test]
        public void GeosStartUp_RegistersReadBackAsTheTables()
        {
            MOS8563 vdc = StartGeosScreen(0);

            for (int register = 0; register < s_geosInitTable.Length; register++)
            {
                // Registers the mode table sets afterwards are checked from that table below.
                if (s_geosInitTable[register] == 0xFF || register == 7)
                {
                    continue;
                }
                Assert.That(GetVdcRegister(vdc, register), Is.EqualTo(s_geosInitTable[register]), $"register {register}");
            }
            byte[] table = s_geosColorModeTables[0];
            for (int i = 0; table[i] != 0xFF; i += 2)
            {
                Assert.That(GetVdcRegister(vdc, table[i]), Is.EqualTo(table[i + 1]), $"register {table[i]}");
            }
        }

        /// <summary>
        /// The select port takes 6 bits, the chip has registers 0 to 36. Selecting a
        /// number above 36 must not fault: a read gives $FF and a write changes nothing.
        /// </summary>
        [Test]
        public void SelectAbove36_ReadsFF_WriteChangesNothing()
        {
            MOS8563 vdc = StartGeosScreen(0);
            StoreByte(vdc, 0x0000, 0x5A);

            for (int register = 37; register < 64; register++)
            {
                vdc.Write(AddrReg, (byte)register);
                vdc.Write(DataReg, 0x12);
                Assert.That(vdc.Read(DataReg), Is.EqualTo(0xFF), $"register {register}");
                Assert.That(vdc.PeekByte(DataReg), Is.EqualTo(0xFF), $"peek register {register}");
            }

            Assert.That(LoadByte(vdc, 0x0000), Is.EqualTo(0x5A), "video RAM untouched");
            Assert.That(GetVdcRegister(vdc, 1), Is.EqualTo(0x50), "register 1 untouched");
        }

        /// <summary>
        /// <see cref="MOS8563.PeekRegister"/> gives every register as the data port would,
        /// and leaves the selected register number and the update address alone, so a test
        /// bench can look at the chip while GEOS runs.
        /// </summary>
        [Test]
        public void PeekRegister_ReadsAsTheDataPort_AndSelectsNothing()
        {
            MOS8563 vdc = StartGeosScreen(0);
            StoreByte(vdc, 0x0123, 0x5A);            // leaves the update address at $0124
            vdc.Write(AddrReg, 26);                  // the running program has register 26 selected

            for (int register = 0; register < 64; register++)
            {
                byte peeked = vdc.PeekRegister(register);
                Assert.That(vdc.Read(DataReg), Is.EqualTo(Scr80Colors), $"register 26 still selected after peeking register {register}");
                if (register != 31)
                {
                    Assert.That(peeked, Is.EqualTo(GetVdcRegister(vdc, register)), $"register {register}");
                    vdc.Write(AddrReg, 26);
                }
            }

            // Register 31 was peeked too: a real read of it would have moved the update address.
            Assert.That(GetVdcRegister(vdc, 18), Is.EqualTo(0x01), "update address high");
            Assert.That(GetVdcRegister(vdc, 19), Is.EqualTo(0x24), "update address low");
            Assert.That(vdc.PeekRegister(31), Is.EqualTo(0x5A), "register 31: the byte last written to it");

            Assert.Throws<System.ArgumentOutOfRangeException>(() => vdc.PeekRegister(64));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => vdc.PeekRegister(-1));
        }

        // ── Colour mode 0: 640x200, one colour pair ──

        /// <summary>
        /// Colour mode 0 gives a 640x200 frame. GEOS keeps "reverse screen" on
        /// (register 24 = $40), so a 1 bit shows the background colour of register 26
        /// (0, black) and a 0 bit the foreground colour (14, light grey): black ink on
        /// a light grey page.
        /// </summary>
        [Test]
        public void Mode0_MonoBitmap_OneBitIsBlackOnLightGrey()
        {
            MOS8563 vdc = StartGeosScreen(0);
            StoreByte(vdc, 0, 0x80);                    // line 0, pixel 0
            StoreByte(vdc, 1, 0x01);                    // line 0, pixel 15
            StoreByte(vdc, (80 * 100) + 40, 0xF0);      // line 100, pixels 320..323
            StoreByte(vdc, (80 * 199) + 79, 0x01);      // line 199, pixel 639 (last pixel)

            vdc.RenderFrame();

            AssertFrameSize(vdc, 640, 200);
            uint ink = VdcPalette.Colors[Black];
            uint page = VdcPalette.Colors[LightGrey];
            Assert.That(Pixel(vdc, 0, 0), Is.EqualTo(ink));
            Assert.That(Pixel(vdc, 1, 0), Is.EqualTo(page));
            Assert.That(Pixel(vdc, 14, 0), Is.EqualTo(page));
            Assert.That(Pixel(vdc, 15, 0), Is.EqualTo(ink));
            Assert.That(Pixel(vdc, 16, 0), Is.EqualTo(page));
            Assert.That(Pixel(vdc, 0, 1), Is.EqualTo(page), "line 1 is not line 0");
            Assert.That(Pixel(vdc, 319, 100), Is.EqualTo(page));
            Assert.That(Pixel(vdc, 320, 100), Is.EqualTo(ink));
            Assert.That(Pixel(vdc, 323, 100), Is.EqualTo(ink));
            Assert.That(Pixel(vdc, 324, 100), Is.EqualTo(page));
            Assert.That(Pixel(vdc, 638, 199), Is.EqualTo(page));
            Assert.That(Pixel(vdc, 639, 199), Is.EqualTo(ink));
        }

        /// <summary>
        /// With "reverse screen" off (register 24 bit 6 clear) the same bits swap
        /// colours: a 1 bit shows the foreground colour of register 26.
        /// </summary>
        [Test]
        public void Mode0_MonoBitmap_ReverseOff_OneBitIsForeground()
        {
            MOS8563 vdc = StartGeosScreen(0);
            SetVdcRegister(vdc, 24, 0x00);
            SetVdcRegister(vdc, 26, (LightGreen << 4) | LightMagenta);
            StoreByte(vdc, 0, 0x80);

            vdc.RenderFrame();

            Assert.That(Pixel(vdc, 0, 0), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 1, 0), Is.EqualTo(VdcPalette.Colors[LightMagenta]));
        }

        /// <summary>
        /// Mode 0 has attributes off (register 25 = $87). Bytes at the attribute
        /// address ($3880) must not colour anything.
        /// </summary>
        [Test]
        public void Mode0_AttributesOff_AttributeRamIsNotUsed()
        {
            MOS8563 vdc = StartGeosScreen(0);
            FillBytes(vdc, 0x3880, 0x5B, 80);

            vdc.RenderFrame();

            Assert.That(Pixel(vdc, 0, 0), Is.EqualTo(VdcPalette.Colors[LightGrey]));
            Assert.That(Pixel(vdc, 639, 7), Is.EqualTo(VdcPalette.Colors[LightGrey]));
        }

        /// <summary>
        /// When GEOS goes to the 40 column screen it writes register 26 = 0 and
        /// register 25 = $80 (kernal/graph/mode.s lines 36-41): bitmap, no attributes,
        /// black on black. The 80 column frame is then all black whatever video RAM holds.
        /// </summary>
        [Test]
        public void SwitchTo40Columns_BlackOnBlack_FrameIsAllBlack()
        {
            MOS8563 vdc = StartGeosScreen(1);
            FillBytes(vdc, 0x0000, 0xA5, 200);
            FillBytes(vdc, 0x3880, 0x5B, 80);
            SetVdcRegister(vdc, 26, 0x00);
            SetVdcRegister(vdc, 25, 0x80);

            vdc.RenderFrame();

            uint[]? frame = vdc.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null);
            int notBlack = 0;
            for (int i = 0; i < frame!.Length; i++)
            {
                if (frame[i] != VdcPalette.Colors[Black])
                {
                    notBlack++;
                }
            }
            Assert.That(notBlack, Is.EqualTo(0));
        }

        // ── Colour mode 1: 640x176 with 8x8 colour cells in 16 KB ──

        /// <summary>
        /// Colour mode 1 shows 22 rows of 8 lines: a 640x176 frame. Each 8x8 cell takes
        /// its two colours from one attribute byte at $3880 + row*80 + column: low
        /// nibble = foreground colour, high nibble = background colour. GEOS keeps
        /// reverse screen on, so a 1 bit shows the high nibble colour and a 0 bit the
        /// low nibble colour.
        /// </summary>
        [Test]
        public void Mode1_176Lines_ColourCellsFromAttributeRam()
        {
            MOS8563 vdc = StartGeosScreen(1);
            // Cell column 3, row 2: attribute $B5 = background 11, foreground 5.
            StoreByte(vdc, 0x3880 + (2 * 80) + 3, (LightMagenta << 4) | LightGreen);
            // Bitmap byte in that cell, second line of the row (line 17): left half set.
            StoreByte(vdc, (17 * 80) + 3, 0xF0);
            // Last cell of the last row (column 79, row 21), last line 175: all bits set.
            StoreByte(vdc, 0x3880 + (21 * 80) + 79, (LightGrey << 4) | LightGreen);
            StoreByte(vdc, (175 * 80) + 79, 0xFF);

            vdc.RenderFrame();

            AssertFrameSize(vdc, 640, 176);
            uint high = VdcPalette.Colors[LightMagenta];
            uint low = VdcPalette.Colors[LightGreen];
            Assert.That(Pixel(vdc, 24, 17), Is.EqualTo(high), "1 bit, reverse on: high nibble colour");
            Assert.That(Pixel(vdc, 27, 17), Is.EqualTo(high));
            Assert.That(Pixel(vdc, 28, 17), Is.EqualTo(low), "0 bit, reverse on: low nibble colour");
            Assert.That(Pixel(vdc, 31, 17), Is.EqualTo(low));
            // The whole 8x8 cell uses this attribute byte: lines 16..23, pixels 24..31.
            Assert.That(Pixel(vdc, 24, 16), Is.EqualTo(low), "first line of the cell, bitmap byte 0");
            Assert.That(Pixel(vdc, 31, 23), Is.EqualTo(low), "last line of the cell, bitmap byte 0");
            // Neighbour cells have attribute 0 (video RAM cleared at reset): black both ways.
            Assert.That(Pixel(vdc, 23, 17), Is.EqualTo(VdcPalette.Colors[Black]), "cell to the left");
            Assert.That(Pixel(vdc, 32, 17), Is.EqualTo(VdcPalette.Colors[Black]), "cell to the right");
            Assert.That(Pixel(vdc, 24, 15), Is.EqualTo(VdcPalette.Colors[Black]), "cell above");
            Assert.That(Pixel(vdc, 24, 24), Is.EqualTo(VdcPalette.Colors[Black]), "cell below");
            // Last pixel of the frame.
            Assert.That(Pixel(vdc, 639, 175), Is.EqualTo(VdcPalette.Colors[LightGrey]));
            Assert.That(Pixel(vdc, 639, 174), Is.EqualTo(VdcPalette.Colors[LightGreen]));
        }

        // ── Colour modes 2, 3, 4: 64 KB video RAM ──

        /// <summary>
        /// Colour mode 2 turns 64 KB addressing on (register 28 bit 4) and puts the
        /// colours at $4000, above the 16000 byte bitmap. On a chip with 64 KB the
        /// bitmap byte at $0000 and the attribute byte at $4000 are two different
        /// cells of memory and both show in the frame.
        /// </summary>
        [Test]
        public void Mode2_64KVideoRam_AttributesAt4000_DoNotOverlayBitmap()
        {
            MOS8563 vdc = StartGeosScreen(2, vramSize: 65536);
            Assert.That(GetVdcRegister(vdc, 28) & 0x10, Is.EqualTo(0x10), "GEOS set 64 KB addressing");

            StoreByte(vdc, 0x0000, 0x0F);
            StoreByte(vdc, 0x4000, (LightMagenta << 4) | LightGreen);
            // Last cell: column 79, row 24, last line 199.
            StoreByte(vdc, (199 * 80) + 79, 0x01);
            StoreByte(vdc, 0x4000 + (24 * 80) + 79, (LightGrey << 4) | LightGreen);

            Assert.That(LoadByte(vdc, 0x0000), Is.EqualTo(0x0F), "bitmap byte still there");
            Assert.That(LoadByte(vdc, 0x4000), Is.EqualTo((LightMagenta << 4) | LightGreen), "attribute byte");

            vdc.RenderFrame();

            AssertFrameSize(vdc, 640, 200);
            Assert.That(Pixel(vdc, 0, 0), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 3, 0), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 4, 0), Is.EqualTo(VdcPalette.Colors[LightMagenta]));
            Assert.That(Pixel(vdc, 7, 0), Is.EqualTo(VdcPalette.Colors[LightMagenta]));
            Assert.That(Pixel(vdc, 638, 199), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 639, 199), Is.EqualTo(VdcPalette.Colors[LightGrey]));
        }

        /// <summary>
        /// Colour mode 3: 50 rows of 4 lines (register 6 = $32, register 9 = $E3).
        /// Still 640x200, but one attribute byte now colours an 8x4 cell.
        /// </summary>
        [Test]
        public void Mode3_ColourCellsAreFourLinesHigh()
        {
            MOS8563 vdc = StartGeosScreen(3, vramSize: 65536);
            // Attribute row 1 covers lines 4..7; row 49 covers lines 196..199.
            StoreByte(vdc, 0x4000 + (1 * 80) + 0, (LightMagenta << 4) | LightGreen);
            StoreByte(vdc, 0x4000 + (49 * 80) + 79, (LightGrey << 4) | LightGreen);

            vdc.RenderFrame();

            AssertFrameSize(vdc, 640, 200);
            Assert.That(Pixel(vdc, 0, 3), Is.EqualTo(VdcPalette.Colors[Black]), "line 3 belongs to row 0");
            Assert.That(Pixel(vdc, 0, 4), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 7, 7), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 0, 8), Is.EqualTo(VdcPalette.Colors[Black]), "line 8 belongs to row 2");
            Assert.That(Pixel(vdc, 639, 195), Is.EqualTo(VdcPalette.Colors[Black]));
            Assert.That(Pixel(vdc, 639, 196), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 639, 199), Is.EqualTo(VdcPalette.Colors[LightGreen]));
        }

        /// <summary>
        /// Colour mode 4: 100 rows of 2 lines (register 6 = $64, register 9 = $E1).
        /// Still 640x200; the last attribute row (99) colours lines 198 and 199 and its
        /// bytes sit at $4000 + 99*80, which only exists with 64 KB.
        /// </summary>
        [Test]
        public void Mode4_HundredRowsOfTwoLines_Is640x200()
        {
            MOS8563 vdc = StartGeosScreen(4, vramSize: 65536);
            StoreByte(vdc, 0x4000 + (99 * 80) + 79, (LightMagenta << 4) | LightGreen);
            StoreByte(vdc, (199 * 80) + 79, 0x0F);
            StoreByte(vdc, 0x4000 + (1 * 80) + 0, (LightGrey << 4) | LightGreen);

            vdc.RenderFrame();

            AssertFrameSize(vdc, 640, 200);
            Assert.That(Pixel(vdc, 0, 1), Is.EqualTo(VdcPalette.Colors[Black]), "line 1 belongs to row 0");
            Assert.That(Pixel(vdc, 0, 2), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 0, 3), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 0, 4), Is.EqualTo(VdcPalette.Colors[Black]), "line 4 belongs to row 2");
            Assert.That(Pixel(vdc, 639, 197), Is.EqualTo(VdcPalette.Colors[Black]));
            Assert.That(Pixel(vdc, 632, 198), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 635, 199), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 636, 199), Is.EqualTo(VdcPalette.Colors[LightMagenta]));
            Assert.That(Pixel(vdc, 639, 199), Is.EqualTo(VdcPalette.Colors[LightMagenta]));
        }

        // ── Register 28 bit 4 and the two video RAM sizes ──

        /// <summary>
        /// 64 KB fitted, 64 KB addressing: all 16 address bits count. A byte at $C000
        /// is not the byte at $0000, $4000 or $8000.
        /// </summary>
        [Test]
        public void RamType_64KFitted_64KAddressing_All16AddressBitsCount()
        {
            MOS8563 vdc = StartGeosScreen(2, vramSize: 65536);
            StoreByte(vdc, 0x0000, 0x11);
            StoreByte(vdc, 0x4000, 0x22);
            StoreByte(vdc, 0x8000, 0x33);
            StoreByte(vdc, 0xC000, 0x44);
            StoreByte(vdc, 0xFFFF, 0x55);

            Assert.That(LoadByte(vdc, 0x0000), Is.EqualTo(0x11));
            Assert.That(LoadByte(vdc, 0x4000), Is.EqualTo(0x22));
            Assert.That(LoadByte(vdc, 0x8000), Is.EqualTo(0x33));
            Assert.That(LoadByte(vdc, 0xC000), Is.EqualTo(0x44));
            Assert.That(LoadByte(vdc, 0xFFFF), Is.EqualTo(0x55));
        }

        /// <summary>
        /// 16 KB fitted, 16 KB addressing (GEOS colour modes 0 and 1): the address
        /// wraps every 16 KB, so $4000, $8000 and $C000 are all the byte at $0000.
        /// </summary>
        [Test]
        public void RamType_16KFitted_16KAddressing_WrapsEvery16K()
        {
            MOS8563 vdc = StartGeosScreen(1);
            StoreByte(vdc, 0x0123, 0x11);

            Assert.That(LoadByte(vdc, 0x4123), Is.EqualTo(0x11));
            Assert.That(LoadByte(vdc, 0x8123), Is.EqualTo(0x11));
            Assert.That(LoadByte(vdc, 0xC123), Is.EqualTo(0x11));

            StoreByte(vdc, 0x3FFF, 0x66);
            StoreByte(vdc, 0x4000, 0x77);
            Assert.That(LoadByte(vdc, 0x0000), Is.EqualTo(0x77), "$4000 is $0000");
            Assert.That(LoadByte(vdc, 0x3FFF), Is.EqualTo(0x66));
        }

        /// <summary>
        /// 16 KB fitted, 64 KB addressing (GEOS colour mode 2 on a machine without
        /// the bigger RAM): the RAM chips have no pins for address bits 8 and 15, so
        /// $4000, $4100 and $C000 are one byte, and it is not the byte the same
        /// address reaches with 16 KB addressing.
        /// </summary>
        [Test]
        public void RamType_16KFitted_64KAddressing_AddressBits8And15AreLost()
        {
            MOS8563 vdc = StartGeosScreen(2, vramSize: 16384);
            StoreByte(vdc, 0x4000, 0x5A);

            Assert.That(LoadByte(vdc, 0x4100), Is.EqualTo(0x5A), "address bit 8 lost");
            Assert.That(LoadByte(vdc, 0xC000), Is.EqualTo(0x5A), "address bit 15 lost");
            Assert.That(LoadByte(vdc, 0x4200), Is.EqualTo(0x00), "address bit 9 counts");
            Assert.That(LoadByte(vdc, 0x4001), Is.EqualTo(0x00), "address bit 0 counts");

            // Back to 16 KB addressing: the byte is now reached at $2000.
            SetVdcRegister(vdc, 28, (byte)(GetVdcRegister(vdc, 28) & 0xEF));
            Assert.That(LoadByte(vdc, 0x2000), Is.EqualTo(0x5A));
        }

        /// <summary>
        /// 64 KB fitted, 16 KB addressing (GEOS colour modes 0 and 1 on a machine with
        /// the bigger RAM): bit 14 is lost, so $4000 is $0000; bit 15 still counts.
        /// The same byte moves when 64 KB addressing is turned on: $0200 becomes $0400.
        /// </summary>
        [Test]
        public void RamType_64KFitted_16KAddressing_Bit14LostAndBytesMoveOnSwitch()
        {
            MOS8563 vdc = StartGeosScreen(1, vramSize: 65536);
            StoreByte(vdc, 0x0200, 0x5A);

            Assert.That(LoadByte(vdc, 0x4200), Is.EqualTo(0x5A), "address bit 14 lost");
            Assert.That(LoadByte(vdc, 0x8200), Is.EqualTo(0x00), "address bit 15 counts");

            SetVdcRegister(vdc, 28, (byte)(GetVdcRegister(vdc, 28) | 0x10));
            Assert.That(LoadByte(vdc, 0x0400), Is.EqualTo(0x5A), "same byte, 64 KB addressing");
            Assert.That(LoadByte(vdc, 0x0200), Is.EqualTo(0x00));
        }

        // ── Changing the fitted RAM and the version after the chip is built ──

        /// <summary>
        /// A machine builds the chip first and reads its options afterwards, so the RAM
        /// size must be changeable on a built chip. After a change to 64 KB, GEOS colour
        /// mode 2 has its attribute bytes at $4000 apart from the bitmap at $0000.
        /// </summary>
        [Test]
        public void SetVideoRamSize_64K_OnABuiltChip_GeosMode2HasItsAttributeRam()
        {
            MOS8563 vdc = new MOS8563();
            Assert.That(vdc.VideoRamSize, Is.EqualTo(16384), "default is 16 KB");

            vdc.SetVideoRamSize(65536);
            vdc.Reset();
            InitVdc(vdc);
            SetColorMode(vdc, 2);

            Assert.That(vdc.VideoRamSize, Is.EqualTo(65536));
            Assert.That(vdc.VideoRam.Length, Is.EqualTo(65536));
            StoreByte(vdc, 0x0000, 0x11);
            StoreByte(vdc, 0x4000, 0x22);
            StoreByte(vdc, 0xC000, 0x33);
            Assert.That(LoadByte(vdc, 0x0000), Is.EqualTo(0x11));
            Assert.That(LoadByte(vdc, 0x4000), Is.EqualTo(0x22));
            Assert.That(LoadByte(vdc, 0xC000), Is.EqualTo(0x33));
        }

        /// <summary>
        /// Going back to 16 KB gives the 16 KB behaviour again, and the new RAM is empty:
        /// nothing written before the change is left.
        /// </summary>
        [Test]
        public void SetVideoRamSize_BackTo16K_WrapsAgain_AndRamIsEmpty()
        {
            MOS8563 vdc = StartGeosScreen(1, vramSize: 65536);
            // Address $0023 reaches RAM byte $0023 with 16 KB and with 64 KB fitted, so a
            // byte that survived the change would be read back here.
            StoreByte(vdc, 0x0023, 0x5A);

            vdc.SetVideoRamSize(16384);

            Assert.That(vdc.VideoRamSize, Is.EqualTo(16384));
            Assert.That(LoadByte(vdc, 0x0023), Is.EqualTo(0x00), "old content is gone");
            StoreByte(vdc, 0x0123, 0x66);
            Assert.That(LoadByte(vdc, 0x8123), Is.EqualTo(0x66), "16 KB fitted: $8123 is $0123");
        }

        /// <summary>
        /// The chip was only ever sold with 16 KB or 64 KB of video RAM. Any other size
        /// is refused, and the chip keeps what it had.
        /// </summary>
        /// <param name="size">A size that is not 16384 or 65536.</param>
        [TestCase(0)]
        [TestCase(32768)]
        [TestCase(65535)]
        public void SetVideoRamSize_NotASizeTheChipHad_IsRefused(int size)
        {
            MOS8563 vdc = new MOS8563();

            Assert.That(() => vdc.SetVideoRamSize(size), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(vdc.VideoRamSize, Is.EqualTo(16384));
        }

        /// <summary>
        /// The version can be set on a built chip; status bits 0-2 follow it and bit 7
        /// (ready) is not disturbed. Only three bits exist.
        /// </summary>
        [Test]
        public void Version_SetOnABuiltChip_ShowsInStatusBits0To2()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            Assert.That(vdc.Read(AddrReg) & 0x07, Is.EqualTo(0));

            vdc.Version = 2;
            Assert.That(vdc.Version, Is.EqualTo(2));
            Assert.That(vdc.Read(AddrReg) & 0x87, Is.EqualTo(0x82));

            vdc.Reset();
            Assert.That(vdc.Read(AddrReg) & 0x07, Is.EqualTo(2), "a reset does not change the chip version");

            vdc.Version = 0xFF;
            Assert.That(vdc.Version, Is.EqualTo(7), "only bits 0-2 exist");
        }

        // ── Block fill and copy ──

        /// <summary>
        /// GEOS draws a solid horizontal line with one stored byte followed by a fill
        /// of the count minus one (kernal/c128/vdc.s VDCFillr4LA). 80 bytes of $FF on
        /// line 10 give a full black line; the bytes before and after stay as they were,
        /// and the update address ends just past the run.
        /// </summary>
        [Test]
        public void Fill_AsGeosDrawsALine_FillsExactlyTheRun()
        {
            MOS8563 vdc = StartGeosScreen(0);

            FillBytes(vdc, 10 * 80, 0xFF, 80);

            Assert.That(GetVdcRegister(vdc, 0x12), Is.EqualTo(((11 * 80) >> 8) & 0xFF), "update address high");
            Assert.That(GetVdcRegister(vdc, 0x13), Is.EqualTo((11 * 80) & 0xFF), "update address low");
            Assert.That(LoadByte(vdc, (10 * 80) - 1), Is.EqualTo(0x00), "byte before the run");
            Assert.That(LoadByte(vdc, 10 * 80), Is.EqualTo(0xFF), "first byte");
            Assert.That(LoadByte(vdc, (10 * 80) + 79), Is.EqualTo(0xFF), "last byte");
            Assert.That(LoadByte(vdc, 11 * 80), Is.EqualTo(0x00), "byte after the run");

            vdc.RenderFrame();
            uint ink = VdcPalette.Colors[Black];
            uint page = VdcPalette.Colors[LightGrey];
            Assert.That(Pixel(vdc, 0, 9), Is.EqualTo(page));
            Assert.That(Pixel(vdc, 0, 10), Is.EqualTo(ink));
            Assert.That(Pixel(vdc, 639, 10), Is.EqualTo(ink));
            Assert.That(Pixel(vdc, 0, 11), Is.EqualTo(page));
        }

        /// <summary>
        /// A GEOS run of one byte writes no count at all (VDCFillr4LA: "subv 1 / beq").
        /// Only that one byte changes.
        /// </summary>
        [Test]
        public void Fill_RunOfOne_StoresOneByte()
        {
            MOS8563 vdc = StartGeosScreen(0);

            FillBytes(vdc, 0x0100, 0xFF, 1);

            Assert.That(LoadByte(vdc, 0x0100), Is.EqualTo(0xFF));
            Assert.That(LoadByte(vdc, 0x0101), Is.EqualTo(0x00));
        }

        /// <summary>
        /// Block copy in 64 KB addressing, the way a colour mode 2 program moves
        /// attribute bytes: register 24 bit 7 on, source in registers 32 and 33,
        /// count 0 = 256 bytes. Source and target both lie above 16 KB.
        /// </summary>
        [Test]
        public void Copy_64KAddressing_CopiesAbove16K_CountZeroIs256()
        {
            MOS8563 vdc = StartGeosScreen(2, vramSize: 65536);
            for (int i = 0; i < 256; i++)
            {
                StoreByte(vdc, 0x4000 + i, (byte)(i ^ 0xA5));
            }
            StoreByte(vdc, 0x4100, 0xEE);   // one past the source run: must not be copied

            SetVdcRegister(vdc, 24, 0x80 | Scr80Polar);   // copy, keep reverse screen
            SetVdcRegister(vdc, 0x12, 0x90);
            SetVdcRegister(vdc, 0x13, 0x00);
            SetVdcRegister(vdc, 32, 0x40);
            SetVdcRegister(vdc, 33, 0x00);
            SetVdcRegister(vdc, 30, 0x00);

            Assert.That(GetVdcRegister(vdc, 0x12), Is.EqualTo(0x91), "update address high after the copy");
            Assert.That(GetVdcRegister(vdc, 0x13), Is.EqualTo(0x00), "update address low after the copy");
            Assert.That(GetVdcRegister(vdc, 32), Is.EqualTo(0x41), "source address high after the copy");
            for (int i = 0; i < 256; i++)
            {
                Assert.That(LoadByte(vdc, 0x9000 + i), Is.EqualTo((byte)(i ^ 0xA5)), $"byte {i}");
            }
            Assert.That(LoadByte(vdc, 0x9100), Is.EqualTo(0x00), "byte after the target run");
            Assert.That(LoadByte(vdc, 0x5000), Is.EqualTo(0x00), "nothing landed 16 KB lower");
        }

        // ── Register 27 (address step per row) and register 23 ──

        /// <summary>
        /// Register 27 is added to the column count to get from one line of the bitmap
        /// to the next, and from one row of attributes to the next. GEOS keeps it 0
        /// (VDC_IniTbl); with 2, line 1 starts at byte 82 and attribute row 1 at $3880 + 82.
        /// </summary>
        [Test]
        public void Register27_AddsToTheRowStep_BitmapAndAttributes()
        {
            MOS8563 vdc = StartGeosScreen(1);
            SetVdcRegister(vdc, 27, 2);
            StoreByte(vdc, 82, 0x80);                                          // line 1, pixel 0
            StoreByte(vdc, 0x3880 + 82, (LightMagenta << 4) | LightGreen);     // row 1, column 0
            StoreByte(vdc, 0x3880, (LightGrey << 4) | LightGreen);             // row 0, column 0

            vdc.RenderFrame();

            Assert.That(Pixel(vdc, 0, 1), Is.EqualTo(VdcPalette.Colors[LightGrey]), "line 1 pixel 0 set, row 0 colours");
            Assert.That(Pixel(vdc, 1, 1), Is.EqualTo(VdcPalette.Colors[LightGreen]));
            Assert.That(Pixel(vdc, 0, 8), Is.EqualTo(VdcPalette.Colors[LightGreen]), "row 1 takes the byte at $3880 + 82");
        }

        /// <summary>
        /// Register 27 counts in text mode too: with 80 columns and a step of 2 the
        /// second text row starts at screen address 82, not 80.
        /// </summary>
        [Test]
        public void Register27_AddsToTheRowStep_TextMode()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            SetVdcRegister(vdc, 1, 80);
            SetVdcRegister(vdc, 6, 25);
            SetVdcRegister(vdc, 9, 7);
            SetVdcRegister(vdc, 23, 7);
            SetVdcRegister(vdc, 28, 0x20);          // character shapes at $2000
            SetVdcRegister(vdc, 26, 0xF0);          // white on black
            SetVdcRegister(vdc, 10, 0x20);          // cursor off
            SetVdcRegister(vdc, 27, 2);
            StoreByte(vdc, 0x2000 + (1 * 16), 0x80);   // character 1, top line: left pixel
            StoreByte(vdc, 82, 0x01);                  // character 1 at row 1, column 0

            vdc.RenderFrame();

            Assert.That(Pixel(vdc, 0, 8), Is.EqualTo(VdcPalette.Colors[15]), "row 1 column 0 shows character 1");
            Assert.That(Pixel(vdc, 16, 8), Is.EqualTo(VdcPalette.Colors[Black]), "row 1 column 2 is empty");
        }

        /// <summary>
        /// Register 23 gives the last line of a row that shows data; lines after it
        /// show as if the bitmap byte were 0. GEOS sets it to 8 with rows of 8 lines
        /// (lines 0..7), so nothing is cut. With 3, lines 4..7 of every row lose their data.
        /// </summary>
        [Test]
        public void Register23_LinesAfterItShowNoBitmapData()
        {
            MOS8563 vdc = StartGeosScreen(0);
            FillBytes(vdc, 3 * 80, 0xFF, 80);   // line 3
            FillBytes(vdc, 4 * 80, 0xFF, 80);   // line 4
            SetVdcRegister(vdc, 23, 3);

            vdc.RenderFrame();

            Assert.That(Pixel(vdc, 0, 3), Is.EqualTo(VdcPalette.Colors[Black]), "line 3 still shows its data");
            Assert.That(Pixel(vdc, 0, 4), Is.EqualTo(VdcPalette.Colors[LightGrey]), "line 4 shows as byte 0");
        }

        // ── Text mode must come back unchanged ──

        /// <summary>
        /// Clearing the bitmap bit (register 25 bit 7) gives the text renderer back:
        /// the byte in screen memory is a character number again, not pixels.
        /// </summary>
        [Test]
        public void BitmapBitCleared_TextModeDrawsCharactersAgain()
        {
            MOS8563 vdc = StartGeosScreen(0);
            SetVdcRegister(vdc, 24, 0x00);             // reverse screen off
            SetVdcRegister(vdc, 26, 0xF0);             // white on black
            SetVdcRegister(vdc, 28, 0x20);             // character shapes at $2000
            StoreByte(vdc, 0x2000 + (0xFF * 16), 0x01);   // character $FF, top line: right pixel
            StoreByte(vdc, 0x0000, 0xFF);

            vdc.RenderFrame();
            Assert.That(Pixel(vdc, 0, 0), Is.EqualTo(VdcPalette.Colors[15]), "bitmap: byte $FF is 8 set pixels");

            SetVdcRegister(vdc, 25, 0x07);             // text, at rest on version 1
            vdc.RenderFrame();
            AssertFrameSize(vdc, 640, 200);
            Assert.That(Pixel(vdc, 0, 0), Is.EqualTo(VdcPalette.Colors[Black]), "text: character $FF, left pixel clear");
            Assert.That(Pixel(vdc, 7, 0), Is.EqualTo(VdcPalette.Colors[15]), "text: character $FF, right pixel set");
        }

        /// <summary>
        /// Every address, for both RAM types and both settings of register 28 bit 4, against the row and
        /// column pins: the chip's column order from the C128 Programmer's Reference Guide, page 333, and
        /// the column pins of the RAMs from the Texas Instruments MOS Memory Data Book 1984 (TMS4416:
        /// A1-A6, TMS4464: A0-A7).
        /// </summary>
        /// <param name="fitted64K">Whether 64 KB is fitted.</param>
        /// <param name="setFor64K">Whether register 28 bit 4 is set.</param>
        [Test]
        public void RamType_EveryAddress_FollowsTheRowAndColumnPins([Values] bool fitted64K, [Values] bool setFor64K)
        {
            // The address bit on DA0 to DA7 at column time.
            int[] column4416 = { 8, 8, 9, 10, 11, 12, 13, 15 };
            int[] column4164 = { 8, 9, 10, 11, 12, 13, 14, 15 };
            int firstPin = fitted64K ? 0 : 1;
            int lastPin = fitted64K ? 7 : 6;
            int[] fitting = fitted64K ? column4164 : column4416;
            int[] chosen = setFor64K ? column4164 : column4416;

            MOS8563 vdc = new MOS8563(vramSize: fitted64K ? 65536 : 16384);
            SetVdcRegister(vdc, 28, setFor64K ? (byte)0x10 : (byte)0x00);

            int wrong = 0;
            for (int address = 0; address < 0x10000; address++)
            {
                int expected = address & 0xFF;
                for (int pin = firstPin; pin <= lastPin; pin++)
                {
                    // The cell's place in VideoRam is counted with the setting that fits the RAM.
                    expected |= ((address >> chosen[pin]) & 1) << fitting[pin];
                }
                if (vdc.MapVideoRamAddress(address) != expected) wrong++;
            }
            Assert.That(wrong, Is.EqualTo(0));
        }
    }
}
