//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Testing;
using RetroCore.Chips.Ibm.Video.Vga;
using NUnit.Framework;

namespace RetroCore.Chips.Ibm.Tests
{
    /// <summary>
    /// Unit tests for the clean-room <see cref="IbmVgaCard"/> — register I/O, the
    /// planar memory engine (write/read modes, chain-4, odd/even), the DAC, the
    /// retrace status timing, and the text / 256-colour / planar renderers.
    /// </summary>
    [TestFixture]
    public partial class IbmVgaCardTests
    {
        // VGA port numbers used by the tests.
        private const uint CrtcIndex = 0x3D4;
        private const uint CrtcData = 0x3D5;
        private const uint SeqIndex = 0x3C4;
        private const uint SeqData = 0x3C5;
        private const uint GfxIndex = 0x3CE;
        private const uint GfxData = 0x3CF;
        private const uint AttrPort = 0x3C0;
        private const uint AttrRead = 0x3C1;
        private const uint MiscWrite = 0x3C2;
        private const uint MiscRead = 0x3CC;
        private const uint Status1 = 0x3DA;
        private const uint DacWriteIdx = 0x3C8;
        private const uint DacReadIdx = 0x3C7;
        private const uint DacData = 0x3C9;
        private const uint DacPelMask = 0x3C6;

        private const uint AperA000 = 0xA0000;
        private const uint AperB800 = 0xB8000;

        // ── Helpers ──────────────────────────────────────────────────────────────────

        /// <summary>
        /// Builds the chip under test: the IBM VGA here. A fixture for a chip built on the VGA
        /// class (a super-VGA) derives from this one and builds its own chip, so every test here
        /// also proves that chip still behaves as a plain VGA.
        /// </summary>
        /// <param name="name">
        /// The chip's name.
        /// </param>
        /// <param name="cgaCompatiblePowerUp">
        /// Whether the chip powers up in the CGA-compatible text state.
        /// </param>
        /// <returns>
        /// The chip.
        /// </returns>
        protected virtual IbmVgaCard CreateCard(string name = "IBM VGA", bool cgaCompatiblePowerUp = false)
        {
            return new IbmVgaCard(name, cgaCompatiblePowerUp);
        }

        /// <summary>
        /// Gets the part number the chip under test names in its metadata.
        /// </summary>
        protected virtual string ExpectedPartNumber => "VGA";

        private static void SetSeq(IbmVgaCard card, byte index, byte value)
        {
            card.WritePort(SeqIndex, index);
            card.WritePort(SeqData, value);
        }

        private static void SetGfx(IbmVgaCard card, byte index, byte value)
        {
            card.WritePort(GfxIndex, index);
            card.WritePort(GfxData, value);
        }

        private static void SetCrtc(IbmVgaCard card, byte index, byte value)
        {
            card.WritePort(CrtcIndex, index);
            card.WritePort(CrtcData, value);
        }

        private static void SetAttr(IbmVgaCard card, byte index, byte value)
        {
            // Reset the index/data flip-flop, then write index then data.
            card.ReadPort(Status1);
            card.WritePort(AttrPort, index);
            card.WritePort(AttrPort, value);
        }

        private static void SetDacEntry(IbmVgaCard card, byte index, byte r6, byte g6, byte b6)
        {
            card.WritePort(DacWriteIdx, index);
            card.WritePort(DacData, r6);
            card.WritePort(DacData, g6);
            card.WritePort(DacData, b6);
        }

        private static bool BufferContains(uint[] buffer, uint argb)
        {
            for (int i = 0; i < buffer.Length; i++)
            {
                if (buffer[i] == argb)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool BufferAnyNonBlack(uint[] buffer)
        {
            for (int i = 0; i < buffer.Length; i++)
            {
                if ((buffer[i] & 0x00FFFFFFu) != 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Engage the chain-4 256-colour memory configuration (mode 13h style).</summary>
        private static void EnableChain4(IbmVgaCard card)
        {
            SetSeq(card, (byte)VgaSequencerRegister.MapMask, 0x0F);
            SetSeq(card, (byte)VgaSequencerRegister.MemoryMode,
                (byte)(VgaSequencerMemoryModeBits.ExtendedMemory | VgaSequencerMemoryModeBits.Chain4));
            SetGfx(card, (byte)VgaGraphicsRegister.Mode, 0x40);          // shift256
            SetGfx(card, (byte)VgaGraphicsRegister.Miscellaneous, 0x01); // graphics
            SetGfx(card, (byte)VgaGraphicsRegister.BitMask, 0xFF);       // BIOS fast-path bit mask
            SetAttr(card, (byte)VgaAttributeRegister.ModeControl, (byte)VgaAttributeModeBits.EightBitColor);
        }

        /// <summary>Engage planar text odd/even addressing (the standard text path).</summary>
        private static void EnableTextOddEven(IbmVgaCard card)
        {
            SetSeq(card, (byte)VgaSequencerRegister.MapMask, 0x03);      // planes 0,1
            SetSeq(card, (byte)VgaSequencerRegister.MemoryMode, (byte)VgaSequencerMemoryModeBits.ExtendedMemory);
            SetGfx(card, (byte)VgaGraphicsRegister.Mode, 0x10);          // odd/even host
            SetGfx(card, (byte)VgaGraphicsRegister.Miscellaneous, 0x0E); // odd/even + B8000 aperture
            SetGfx(card, (byte)VgaGraphicsRegister.BitMask, 0xFF);
        }

        /// <summary>Engage planar 16-colour write mode 0 with all planes enabled (mode 12h style).</summary>
        private static void EnablePlanar16(IbmVgaCard card)
        {
            SetSeq(card, (byte)VgaSequencerRegister.MapMask, 0x0F);
            SetSeq(card, (byte)VgaSequencerRegister.MemoryMode,
                (byte)(VgaSequencerMemoryModeBits.ExtendedMemory | VgaSequencerMemoryModeBits.OddEvenDisable));
            SetGfx(card, (byte)VgaGraphicsRegister.Mode, 0x00);
            SetGfx(card, (byte)VgaGraphicsRegister.Miscellaneous, 0x05); // graphics + A0000/64KB aperture
            SetGfx(card, (byte)VgaGraphicsRegister.BitMask, 0xFF);
            // CRT mode control E3h, byte mode, as the VGA BIOS mode tables set it for the
            // 16-colour modes 0Dh, 0Eh, 10h and 12h. Added 2026-11-19 when word mode (CR17
            // bit 6 = 0, the power-up value) began to rotate the display address; before
            // that the 16-colour tests passed with CR17 = 0, which a real card would show
            // from different memory.
            SetCrtc(card, (byte)VgaCrtcRegister.ModeControl, 0xE3);
        }

        // ── Construction + identity ──────────────────────────────────────────────────

        [Test]
        public void Construction_maps_io_ports_and_memory_aperture()
        {
            IbmVgaCard card = CreateCard();

            Assert.That(card.StartPort, Is.EqualTo(0x3B0u));
            Assert.That(card.EndPort, Is.EqualTo(0x3DFu));
            Assert.That(card.StartAddress, Is.EqualTo(0xA0000u));
            Assert.That(card.EndAddress, Is.EqualTo(0xBFFFFu));
            Assert.That(card.Size, Is.EqualTo(0x20000u));

            Assert.That(card.IsMappedPort(CrtcIndex), Is.True);
            Assert.That(card.IsMappedPort(0x3C0), Is.True);
            Assert.That(card.IsMappedPort(0x3CF), Is.True);
            Assert.That(card.IsMappedPort(0x3CB), Is.False); // unused gap
            Assert.That(card.IsMappedPort(0x3F0), Is.False); // FDC, not VGA

            Assert.That(card.IsMappedAddress(0xA8000), Is.True);
            Assert.That(card.IsMappedAddress(0xC0000), Is.False);
        }

        [Test]
        public void Chip_metadata_present()
        {
            RetroCore.Abstractions.Chips.IChip card = CreateCard();
            Assert.That(card.GetChipMetadata(), Is.Not.Null);
            Assert.That(card.GetChipMetadata()!.PartNumber, Is.EqualTo(ExpectedPartNumber));
        }

        // ── Indexed register round-trips ─────────────────────────────────────────────

        [Test]
        public void Crtc_register_roundtrips_through_index_and_data_ports()
        {
            IbmVgaCard card = CreateCard();
            SetCrtc(card, (byte)VgaCrtcRegister.HorizontalDisplayEnd, 0x4F);

            card.WritePort(CrtcIndex, (byte)VgaCrtcRegister.HorizontalDisplayEnd);
            Assert.That(card.ReadPort(CrtcData), Is.EqualTo(0x4F));
        }

        [Test]
        public void Sequencer_and_graphics_registers_roundtrip()
        {
            IbmVgaCard card = CreateCard();
            SetSeq(card, (byte)VgaSequencerRegister.MapMask, 0x0A);
            SetGfx(card, (byte)VgaGraphicsRegister.BitMask, 0x3C);

            card.WritePort(SeqIndex, (byte)VgaSequencerRegister.MapMask);
            Assert.That(card.ReadPort(SeqData), Is.EqualTo(0x0A));
            card.WritePort(GfxIndex, (byte)VgaGraphicsRegister.BitMask);
            Assert.That(card.ReadPort(GfxData), Is.EqualTo(0x3C));
        }

        [Test]
        public void Attribute_flip_flop_alternates_index_then_data_and_resets_on_status_read()
        {
            IbmVgaCard card = CreateCard();

            // Reset flip-flop to "index", select overscan register, write data.
            card.ReadPort(Status1);
            card.WritePort(AttrPort, (byte)VgaAttributeRegister.OverscanColor);
            card.WritePort(AttrPort, 0x2A);

            card.WritePort(AttrPort, (byte)VgaAttributeRegister.OverscanColor);
            Assert.That(card.ReadPort(AttrRead), Is.EqualTo(0x2A));

            // A status read must re-arm the index phase: the next 0x3C0 write is an index.
            card.ReadPort(Status1);
            card.WritePort(AttrPort, (byte)VgaAttributeRegister.OverscanColor);
            card.WritePort(AttrPort, 0x15);
            card.WritePort(AttrPort, (byte)VgaAttributeRegister.OverscanColor);
            Assert.That(card.ReadPort(AttrRead), Is.EqualTo(0x15));
        }

        /// <summary>
        /// A card that sleeps between the points where its raster shows a change gives the same status and
        /// the same retrace ticks as one clocked on every clock, across a change of the screen's size.
        /// </summary>
        [Test]
        public void Sleeping_card_shows_the_raster_of_one_clocked_every_clock()
        {
            IbmVgaCard sleeper = CreateCard();
            IbmVgaCard awake = CreateCard();
            var sleeperEdges = new List<long>();
            var awakeEdges = new List<long>();
            long now = 0;
            sleeper.OnVsync += (bool active) => sleeperEdges.Add(active ? now : -now);
            awake.OnVsync += (bool active) => awakeEdges.Add(active ? now : -now);
            var check = new SleepCheck(25_000_000, 3_146_000, sleeper, awake);
            uint seed = 5;
            for (int round = 0; round < 3_000; round++)
            {
                seed = seed * 1103515245 + 12345;
                for (int i = 1 + (int)((seed >> 16) % 900); i > 0; i--)
                {
                    check.Tick();
                    now++;
                }
                if (round == 1_500)
                {
                    // CRTC vertical total (index 6) lower: a shorter frame from the middle of one.
                    sleeper.WritePort(0x3D4, 0x06);
                    awake.WritePort(0x3D4, 0x06);
                    sleeper.WritePort(0x3D5, 0x60);
                    awake.WritePort(0x3D5, 0x60);
                }
                Assert.That(sleeper.ReadPort(Status1), Is.EqualTo(awake.ReadPort(Status1)), "status at tick " + now);
            }

            Assert.That(awakeEdges.Count, Is.GreaterThan(4));
            Assert.That(sleeperEdges, Is.EqualTo(awakeEdges));
        }

        [Test]
        public void Misc_output_register_roundtrips()
        {
            IbmVgaCard card = CreateCard();
            card.WritePort(MiscWrite, 0x67);
            Assert.That(card.ReadPort(MiscRead), Is.EqualTo(0x67));
        }

        [Test]
        public void Dac_palette_write_then_read_roundtrips_components()
        {
            IbmVgaCard card = CreateCard();
            SetDacEntry(card, 5, 0x3F, 0x20, 0x01);

            card.WritePort(DacReadIdx, 5);
            Assert.That(card.ReadPort(DacData), Is.EqualTo(0x3F));
            Assert.That(card.ReadPort(DacData), Is.EqualTo(0x20));
            Assert.That(card.ReadPort(DacData), Is.EqualTo(0x01));
        }

        // ── Planar write/read modes ──────────────────────────────────────────────────

        [Test]
        public void Write_mode_0_with_map_mask_writes_only_enabled_planes()
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);
            // Restrict writes to plane 1 only.
            SetSeq(card, (byte)VgaSequencerRegister.MapMask, 0x02);

            card.WriteByte(AperA000, 0xFF);

            Assert.That(card.ReadPlaneByte(0, 0), Is.EqualTo(0x00));
            Assert.That(card.ReadPlaneByte(1, 0), Is.EqualTo(0xFF));
            Assert.That(card.ReadPlaneByte(2, 0), Is.EqualTo(0x00));
            Assert.That(card.ReadPlaneByte(3, 0), Is.EqualTo(0x00));
        }

        [Test]
        public void Write_mode_0_set_reset_drives_constant_into_enabled_planes()
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);
            // Enable set/reset on all planes; set/reset value selects planes 0 and 2.
            SetGfx(card, (byte)VgaGraphicsRegister.EnableSetReset, 0x0F);
            SetGfx(card, (byte)VgaGraphicsRegister.SetReset, 0x05);

            // Host byte selects which bit positions are written (write mode 0 expands it,
            // but with enable-set/reset on, the plane VALUE comes from set/reset).
            card.WriteByte(AperA000, 0xFF);

            Assert.That(card.ReadPlaneByte(0, 0), Is.EqualTo(0xFF)); // set/reset bit 0
            Assert.That(card.ReadPlaneByte(1, 0), Is.EqualTo(0x00));
            Assert.That(card.ReadPlaneByte(2, 0), Is.EqualTo(0xFF)); // set/reset bit 2
            Assert.That(card.ReadPlaneByte(3, 0), Is.EqualTo(0x00));
        }

        [Test]
        public void Write_mode_0_bit_mask_blends_new_data_with_latch()
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);

            // Pre-fill plane 0 with 0xFF via direct seed, then load the latch by reading.
            card.WritePlaneByte(0, 0, 0xFF);
            card.ReadByte(AperA000); // loads the latch from cell 0

            // Bit mask = 0x0F: only low nibble comes from new data (0x00), high nibble
            // is preserved from the latch (0xFF).
            SetGfx(card, (byte)VgaGraphicsRegister.BitMask, 0x0F);
            SetSeq(card, (byte)VgaSequencerRegister.MapMask, 0x01); // plane 0 only
            card.WriteByte(AperA000, 0x00);

            Assert.That(card.ReadPlaneByte(0, 0), Is.EqualTo(0xF0));
        }

        [Test]
        public void Write_mode_1_copies_latch_to_all_enabled_planes()
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);

            // Seed a known 4-plane cell, load it into the latch by reading.
            card.WritePlaneByte(0, 0, 0x11);
            card.WritePlaneByte(1, 0, 0x22);
            card.WritePlaneByte(2, 0, 0x33);
            card.WritePlaneByte(3, 0, 0x44);
            card.ReadByte(AperA000); // latch = {11,22,33,44}

            SetGfx(card, (byte)VgaGraphicsRegister.Mode, 0x01); // write mode 1
            card.WriteByte(AperA000 + 4, 0x00);                 // host data ignored

            Assert.That(card.ReadPlaneByte(0, 4), Is.EqualTo(0x11));
            Assert.That(card.ReadPlaneByte(1, 4), Is.EqualTo(0x22));
            Assert.That(card.ReadPlaneByte(2, 4), Is.EqualTo(0x33));
            Assert.That(card.ReadPlaneByte(3, 4), Is.EqualTo(0x44));
        }

        [Test]
        public void Read_mode_0_returns_plane_selected_by_read_map_select()
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);
            card.WritePlaneByte(0, 0, 0xA0);
            card.WritePlaneByte(1, 0, 0xB1);
            card.WritePlaneByte(2, 0, 0xC2);
            card.WritePlaneByte(3, 0, 0xD3);

            SetGfx(card, (byte)VgaGraphicsRegister.ReadMapSelect, 2);
            Assert.That(card.ReadByte(AperA000), Is.EqualTo(0xC2));
            SetGfx(card, (byte)VgaGraphicsRegister.ReadMapSelect, 3);
            Assert.That(card.ReadByte(AperA000), Is.EqualTo(0xD3));
        }

        [Test]
        public void Read_mode_1_colour_compare_reports_matching_pixels()
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);

            // Pixel 7 (bit 0x80) has colour 0b1111 (all planes set), the rest are 0.
            card.WritePlaneByte(0, 0, 0x80);
            card.WritePlaneByte(1, 0, 0x80);
            card.WritePlaneByte(2, 0, 0x80);
            card.WritePlaneByte(3, 0, 0x80);

            SetGfx(card, (byte)VgaGraphicsRegister.Mode, 0x08);          // read mode 1
            SetGfx(card, (byte)VgaGraphicsRegister.ColorCompare, 0x0F);  // compare against colour 15
            SetGfx(card, (byte)VgaGraphicsRegister.ColorDontCare, 0x0F); // all planes matter

            // Only bit 0x80 matches colour 15 -> result has just that bit set.
            Assert.That(card.ReadByte(AperA000), Is.EqualTo(0x80));
        }

        [Test]
        public void Peek_byte_does_not_disturb_the_cpu_latch()
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);

            // Load the latch from cell 0 = {AA,..} then PEEK a different cell.
            card.WritePlaneByte(0, 0, 0xAA);
            card.WritePlaneByte(0, 1, 0x55);
            card.ReadByte(AperA000);     // latch <- cell 0
            card.PeekByte(AperA000 + 1); // must NOT reload the latch

            // Write mode 1 copies the latch — proving the latch still holds cell 0.
            SetSeq(card, (byte)VgaSequencerRegister.MapMask, 0x01);
            SetGfx(card, (byte)VgaGraphicsRegister.Mode, 0x01);
            card.WriteByte(AperA000 + 8, 0x00);
            Assert.That(card.ReadPlaneByte(0, 8), Is.EqualTo(0xAA));
        }

        // ── Chain-4 (mode 13h) addressing ────────────────────────────────────────────

        [Test]
        public void Chain4_distributes_consecutive_bytes_across_planes()
        {
            IbmVgaCard card = CreateCard();
            EnableChain4(card);

            // Four consecutive CPU bytes land in planes 0,1,2,3 of cell 0.
            card.WriteByte(AperA000 + 0, 0x10);
            card.WriteByte(AperA000 + 1, 0x11);
            card.WriteByte(AperA000 + 2, 0x12);
            card.WriteByte(AperA000 + 3, 0x13);

            Assert.That(card.ReadPlaneByte(0, 0), Is.EqualTo(0x10));
            Assert.That(card.ReadPlaneByte(1, 0), Is.EqualTo(0x11));
            Assert.That(card.ReadPlaneByte(2, 0), Is.EqualTo(0x12));
            Assert.That(card.ReadPlaneByte(3, 0), Is.EqualTo(0x13));

            // And reads round-trip the same bytes.
            Assert.That(card.ReadByte(AperA000 + 0), Is.EqualTo(0x10));
            Assert.That(card.ReadByte(AperA000 + 3), Is.EqualTo(0x13));
        }

        // ── Odd/even (text) addressing ───────────────────────────────────────────────

        [Test]
        public void Odd_even_text_routes_char_to_plane0_and_attr_to_plane1()
        {
            IbmVgaCard card = CreateCard();
            EnableTextOddEven(card);

            // Character cell 0: char byte at B8000, attribute at B8001.
            card.WriteByte(AperB800 + 0, (byte)'A');
            card.WriteByte(AperB800 + 1, 0x1F);

            Assert.That(card.ReadPlaneByte(0, 0), Is.EqualTo((byte)'A'));
            Assert.That(card.ReadPlaneByte(1, 0), Is.EqualTo(0x1F));

            // Character cell 1: char at B8002 -> plane 0 offset 2, attribute at B8003 ->
            // plane 1 offset 2. The address is not shifted down. IBM, Miscellaneous Graphics
            // register bit 1 (as quoted by FreeVGA, "Graphics Registers"): "this bit directs
            // the system address bit, A0, to be replaced by a higher-order bit. The odd map
            // is then selected when A0 is 1, and the even map when A0 is 0." The CRT
            // controller's word mode (CR17 bit 6 = 0) reads the cell there. Until 2026-11-19
            // this test expected offset 1, the halved address of the old model.
            card.WriteByte(AperB800 + 2, (byte)'B');
            card.WriteByte(AperB800 + 3, 0x2F);
            Assert.That(card.ReadPlaneByte(0, 2), Is.EqualTo((byte)'B'));
            Assert.That(card.ReadPlaneByte(1, 2), Is.EqualTo(0x2F));
            Assert.That(card.ReadPlaneByte(0, 1), Is.EqualTo(0x00), "nothing at the halved address");
        }

        [Test]
        public void Odd_even_write_in_graphics_memory_keeps_its_address_and_stays_off_a_640x480_picture()
        {
            // What Windows for Workgroups 3.11 in enhanced mode does (measured 2026-11-19): with
            // the 640x480 16-colour picture showing (CR17 in byte mode), it switches odd/even
            // on and clears an 80x25 text page with 0720h words in the unused video memory
            // above the picture, from about AA000h. The picture is 80 bytes x 480 lines =
            // 9600h bytes of each plane; A09Ah is above it. Halving the address put the bytes
            // at 504Dh, on line 256 of the picture, as stripes.
            IbmVgaCard card = CreateCard();
            SetCrtc(card, 0x17, 0xE3);  // mode 12h CRT mode control: byte mode
            SetSeq(card, (byte)VgaSequencerRegister.MapMask, 0x03);
            SetSeq(card, (byte)VgaSequencerRegister.MemoryMode, (byte)VgaSequencerMemoryModeBits.ExtendedMemory);
            SetGfx(card, (byte)VgaGraphicsRegister.Mode, 0x10);          // odd/even host
            SetGfx(card, (byte)VgaGraphicsRegister.Miscellaneous, 0x07); // chain odd/even, A0000 64 KB, graphics
            SetGfx(card, (byte)VgaGraphicsRegister.BitMask, 0xFF);

            card.WriteByte(AperA000 + 0xA09A, 0x20);
            card.WriteByte(AperA000 + 0xA09B, 0x07);

            Assert.That(card.ReadPlaneByte(0, 0xA09A), Is.EqualTo(0x20), "the space, plane 0, at its own address");
            Assert.That(card.ReadPlaneByte(1, 0xA09A), Is.EqualTo(0x07), "the attribute, plane 1, at its own address");
            Assert.That(card.ReadPlaneByte(0, 0x504D), Is.EqualTo(0x00), "nothing on line 256 of the picture");
            Assert.That(card.ReadPlaneByte(1, 0x504D), Is.EqualTo(0x00), "nothing on line 256 of the picture");
        }

        [Test]
        public void Word_mode_reads_text_cell_n_at_plane_offset_2n_and_puts_ma13_or_ma15_on_bit_0()
        {
            // IBM, CRT Mode Control bit 6 (as quoted by FreeVGA, "CRT Controller Registers"):
            // "The word mode shifts the memory-address counter bits to the left by one bit;
            // the most-significant bit of the counter appears on the least-significant bit of
            // the memory address outputs." Bit 5 picks MA13 (0) or MA15 (1) for that bit.
            IbmVgaCard card = CreateCard();
            card.WritePlaneByte(0, 2 * 5, (byte)'W');              // cell 5, word mode
            card.WritePlaneByte(0, 5, (byte)'b');                  // cell 5, byte mode
            card.WritePlaneByte(0, ((0x2000 + 3) << 1 | 1) & 0xFFFF, (byte)'M'); // cell 2003h, MA13 = 1

            SetCrtc(card, 0x13, 40);
            SetCrtc(card, 0x17, 0x00);  // word mode, MA13 on bit 0
            Assert.That(card.PeekTextCharacter(0, 5), Is.EqualTo((byte)'W'));

            SetCrtc(card, 0x0C, 0x20);  // start address 2000h
            Assert.That(card.PeekTextCharacter(0, 3), Is.EqualTo((byte)'M'), "MA13 of 2003h appears on bit 0");

            SetCrtc(card, 0x0C, 0x00);
            SetCrtc(card, 0x17, 0x40);  // byte mode
            Assert.That(card.PeekTextCharacter(0, 5), Is.EqualTo((byte)'b'));
        }

        [Test]
        public void Peek_text_character_follows_the_display_start_address_and_row_stride()
        {
            // A console that scrolls by moving the start address: row 0 of the screen is
            // display cell 80 * 3 = 240, so B8000 + 240 * 2. Offset 40 words = 80 cells a row.
            IbmVgaCard card = CreateCard();
            EnableTextOddEven(card);
            SetCrtc(card, 0x13, 40);       // Offset: 40 words = 80 cells per row
            SetCrtc(card, 0x0C, 0x00);     // Start address high
            SetCrtc(card, 0x0D, 240);      // Start address low: cell 240
            card.WriteByte(AperB800 + 0, (byte)'S');                  // cell 0: off the screen now
            card.WriteByte(AperB800 + 240 * 2, (byte)'T');            // row 0, column 0
            card.WriteByte(AperB800 + (240 + 80 + 5) * 2, (byte)'U'); // row 1, column 5

            Assert.That(card.PeekTextCharacter(0, 0), Is.EqualTo((byte)'T'));
            Assert.That(card.PeekTextCharacter(1, 5), Is.EqualTo((byte)'U'));

            SetCrtc(card, 0x0D, 0);        // start address back to cell 0
            Assert.That(card.PeekTextCharacter(0, 0), Is.EqualTo((byte)'S'));
        }

        // ── Retrace status timing ────────────────────────────────────────────────────

        [Test]
        public void Input_status1_retrace_bits_toggle_over_a_frame_of_ticks()
        {
            IbmVgaCard card = CreateCard();

            bool sawVretrace = false;
            bool sawNotVretrace = false;
            bool sawDisplayActive = false;

            // Run a couple of full frames worth of character clocks.
            for (int i = 0; i < 449 * 525 * 2; i++)
            {
                card.Tick();
                byte status = card.ReadPort(Status1);
                if ((status & (byte)VgaInputStatus1Bits.VerticalRetrace) != 0)
                {
                    sawVretrace = true;
                }
                else
                {
                    sawNotVretrace = true;
                }
                if ((status & (byte)VgaInputStatus1Bits.DisplayDisabled) == 0)
                {
                    sawDisplayActive = true;
                }
            }

            Assert.That(sawVretrace, Is.True, "vertical retrace bit never asserted");
            Assert.That(sawNotVretrace, Is.True, "vertical retrace bit never cleared");
            Assert.That(sawDisplayActive, Is.True, "display-active phase never seen");
        }

        // ── Rendering: text mode 03h ─────────────────────────────────────────────────

        [Test]
        public void Text_mode_renders_a_visible_glyph_in_its_foreground_colour()
        {
            IbmVgaCard card = CreateCard();

            // Standard CGA white-on-black attribute palette is the default.
            // Seed character 'X' (code 0x58) at cell 0, attribute 0x0F (bright white).
            card.WritePlaneByte(0, 0, 0x58);
            card.WritePlaneByte(1, 0, 0x0F);

            // Seed a solid 16-row glyph for code 0x58 into plane 2 (font area).
            for (int row = 0; row < 16; row++)
            {
                card.WritePlaneByte(2, (uint)(0x58 * 32 + row), 0xFF);
            }

            uint[]? buffer = card.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);
            Assert.That(BufferAnyNonBlack(buffer!), Is.True, "text render produced an all-black frame");
            // Bright white DAC entry 15 = 0xFFFFFFFF.
            Assert.That(BufferContains(buffer!, 0xFFFFFFFFu), Is.True, "foreground colour not present");
        }

        [Test]
        public void Text_mode_capabilities_default_to_eighty_by_twentyfive()
        {
            IbmVgaCard card = CreateCard();
            card.GetDisplayBuffer(); // forces a capabilities recompute

            Assert.That(card.Capabilities.VideoMode, Does.Contain("80x25 text"));
        }

        // ── Rendering: 256-colour mode 13h ───────────────────────────────────────────

        [Test]
        public void Packed_256_mode_renders_pixels_through_the_dac()
        {
            IbmVgaCard card = CreateCard();
            EnableChain4(card);
            // Program a mode-13h-ish geometry: 40 char clocks * 8 = 320 wide, 200 tall.
            SetCrtc(card, (byte)VgaCrtcRegister.HorizontalDisplayEnd, 39);
            SetCrtc(card, (byte)VgaCrtcRegister.VerticalDisplayEnd, 199);
            SetCrtc(card, (byte)VgaCrtcRegister.Offset, 40);
            SetCrtc(card, (byte)VgaCrtcRegister.MaximumScanLine, 0);

            // Program DAC entry 42 to pure red and paint the first pixels with it.
            SetDacEntry(card, 42, 0x3F, 0x00, 0x00);
            for (int x = 0; x < 320; x++)
            {
                card.WriteByte(AperA000 + (uint)x, 42);
            }

            uint[]? buffer = card.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);
            Assert.That(card.Capabilities.Width, Is.EqualTo(320));
            Assert.That(card.Capabilities.Height, Is.EqualTo(200));
            Assert.That(BufferContains(buffer!, 0xFFFF0000u), Is.True, "expected red (DAC 42) pixels");
        }

        /// <summary>
        /// Mode 13h as the BIOS sets it (80 character clocks, 400 lines, CR09 = 41h): 640 x 400
        /// dots, each pixel two dots wide (AR10 bit 6) and each memory row on two scan lines
        /// (cell height 2). Found 2026-11-18 with Quake: the picture came out as row y and row
        /// y + 1 side by side, in the top half of the screen only.
        /// </summary>
        [Test]
        public void Mode13h_shows_each_pixel_two_dots_wide_and_each_row_on_two_lines()
        {
            IbmVgaCard card = CreateCard();
            EnableChain4(card);
            SetCrtc(card, (byte)VgaCrtcRegister.HorizontalDisplayEnd, 79);
            SetCrtc(card, (byte)VgaCrtcRegister.VerticalDisplayEnd, 0x8F);
            SetCrtc(card, (byte)VgaCrtcRegister.Overflow, 0x02);          // 18Fh: 400 lines
            SetCrtc(card, (byte)VgaCrtcRegister.Offset, 40);
            SetCrtc(card, (byte)VgaCrtcRegister.MaximumScanLine, 0x41);   // cell height 2

            SetDacEntry(card, 1, 0x3F, 0x00, 0x00);
            SetDacEntry(card, 2, 0x00, 0x3F, 0x00);
            SetDacEntry(card, 3, 0x00, 0x00, 0x3F);
            card.WriteByte(AperA000 + 0, 1);         // row 0, pixel 0: red
            card.WriteByte(AperA000 + 1, 2);         // row 0, pixel 1: green
            card.WriteByte(AperA000 + 320, 3);       // row 1, pixel 0: blue
            card.WriteByte(AperA000 + 199 * 320 + 319, 1); // last row, last pixel: red

            uint[] frame = card.GetDisplayBuffer()!;
            Assert.That(card.Capabilities.Width, Is.EqualTo(640));
            Assert.That(card.Capabilities.Height, Is.EqualTo(400));
            const uint red = 0xFFFF0000u;
            const uint green = 0xFF00FF00u;
            const uint blue = 0xFF0000FFu;
            Assert.That(frame[0], Is.EqualTo(red), "dot 0 of line 0 is pixel 0");
            Assert.That(frame[1], Is.EqualTo(red), "dot 1 of line 0 is still pixel 0");
            Assert.That(frame[2], Is.EqualTo(green), "dot 2 of line 0 is pixel 1");
            Assert.That(frame[3], Is.EqualTo(green));
            Assert.That(frame[640], Is.EqualTo(red), "line 1 shows row 0 again");
            Assert.That(frame[2 * 640], Is.EqualTo(blue), "line 2 shows row 1");
            Assert.That(frame[3 * 640], Is.EqualTo(blue));
            Assert.That(frame[398 * 640 + 638], Is.EqualTo(red), "row 199 is on lines 398 and 399");
            Assert.That(frame[399 * 640 + 639], Is.EqualTo(red));
        }

        /// <summary>
        /// CR09 bit 7 (Scan Double) shows every scan line twice, on top of the cell height.
        /// </summary>
        [Test]
        public void Packed_256_scan_double_shows_every_row_on_two_lines()
        {
            IbmVgaCard card = CreateCard();
            EnableChain4(card);
            SetCrtc(card, (byte)VgaCrtcRegister.HorizontalDisplayEnd, 79);
            SetCrtc(card, (byte)VgaCrtcRegister.VerticalDisplayEnd, 0x8F);
            SetCrtc(card, (byte)VgaCrtcRegister.Overflow, 0x02);
            SetCrtc(card, (byte)VgaCrtcRegister.Offset, 40);
            SetCrtc(card, (byte)VgaCrtcRegister.MaximumScanLine, 0x80);   // Scan Double, cell height 1

            SetDacEntry(card, 3, 0x00, 0x00, 0x3F);
            card.WriteByte(AperA000 + 320, 3);       // row 1, pixel 0: blue

            uint[] frame = card.GetDisplayBuffer()!;
            Assert.That(frame[1 * 640], Is.Not.EqualTo(0xFF0000FFu), "line 1 is still row 0");
            Assert.That(frame[2 * 640], Is.EqualTo(0xFF0000FFu), "line 2 is row 1");
            Assert.That(frame[3 * 640], Is.EqualTo(0xFF0000FFu), "line 3 is row 1 again");
        }

        // ── Rendering: planar 16-colour ──────────────────────────────────────────────

        /// <summary>
        /// Mode 0Dh as the BIOS sets it (40 character clocks, 400 lines, CR09 = C0h, Scan
        /// Double): each memory row is shown on two scan lines.
        /// </summary>
        [Test]
        public void Planar_16_scan_double_shows_each_row_on_two_lines()
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);
            SetCrtc(card, (byte)VgaCrtcRegister.HorizontalDisplayEnd, 39);
            SetCrtc(card, (byte)VgaCrtcRegister.VerticalDisplayEnd, 0x8F);
            SetCrtc(card, (byte)VgaCrtcRegister.Overflow, 0x02);
            SetCrtc(card, (byte)VgaCrtcRegister.Offset, 20);
            SetCrtc(card, (byte)VgaCrtcRegister.MaximumScanLine, 0xC0);

            card.WritePlaneByte(0, 40, 0xFF);        // row 1, first 8 pixels: colour 1

            uint[] frame = card.GetDisplayBuffer()!;
            Assert.That(card.Capabilities.Width, Is.EqualTo(320));
            Assert.That(card.Capabilities.Height, Is.EqualTo(400));
            uint background = frame[0];
            Assert.That(frame[1 * 320], Is.EqualTo(background), "line 1 is still row 0");
            Assert.That(frame[2 * 320], Is.Not.EqualTo(background), "line 2 is row 1");
            Assert.That(frame[3 * 320], Is.EqualTo(frame[2 * 320]), "line 3 is row 1 again");
            Assert.That(frame[4 * 320], Is.EqualTo(background), "line 4 is row 2");
        }

        [Test]
        public void Planar_16_mode_renders_pixels_through_attribute_palette_and_dac()
        {
            IbmVgaCard card = CreateCard();
            EnablePlanar16(card);
            // 640x480-ish geometry (80 char clocks * 8 = 640).
            SetCrtc(card, (byte)VgaCrtcRegister.HorizontalDisplayEnd, 79);
            SetCrtc(card, (byte)VgaCrtcRegister.VerticalDisplayEnd, 0xDF); // 223 low
            SetCrtc(card, (byte)VgaCrtcRegister.Overflow, 0x02);           // +256 -> 480
            SetCrtc(card, (byte)VgaCrtcRegister.Offset, 40);
            SetCrtc(card, (byte)VgaCrtcRegister.MaximumScanLine, 0);

            // Pixel colour 1 (plane 0 set) -> attribute palette[1] -> DAC[1] = CGA blue.
            card.WritePlaneByte(0, 0, 0xFF); // first 8 pixels = colour 1

            uint[]? buffer = card.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);
            Assert.That(card.Capabilities.Width, Is.EqualTo(640));
            Assert.That(card.Capabilities.Height, Is.EqualTo(480));
            Assert.That(BufferAnyNonBlack(buffer!), Is.True, "planar render produced an all-black frame");
        }

        [Test]
        public void Pel_mask_gates_the_dac_index_in_256_mode()
        {
            IbmVgaCard card = CreateCard();
            EnableChain4(card);
            SetCrtc(card, (byte)VgaCrtcRegister.HorizontalDisplayEnd, 39);
            SetCrtc(card, (byte)VgaCrtcRegister.VerticalDisplayEnd, 199);
            SetCrtc(card, (byte)VgaCrtcRegister.Offset, 40);

            // Entry 0 = black, entry 0xFF = white. Paint pixel value 0xFF but mask to 0x00.
            SetDacEntry(card, 0x00, 0x00, 0x00, 0x00);
            SetDacEntry(card, 0xFF, 0x3F, 0x3F, 0x3F);
            card.WritePort(DacPelMask, 0x00); // force every index to 0
            for (int x = 0; x < 320; x++)
            {
                card.WriteByte(AperA000 + (uint)x, 0xFF);
            }

            uint[]? buffer = card.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);
            Assert.That(BufferContains(buffer!, 0xFFFFFFFFu), Is.False, "PEL mask should have forced index 0");
        }

        // ── CGA-compatible power-up ──────────────────────────────────────────────────

        [Test]
        public void Cga_compatible_power_up_renders_text_written_straight_to_b8000()
        {
            // Mimics a non-VGA system BIOS: it only writes char/attr pairs to B8000 and
            // never touches the Sequencer / Graphics / Attribute registers.
            IbmVgaCard card = CreateCard("VGA", cgaCompatiblePowerUp: true);

            // Seed the font for 'H' (0x48) into plane 2 (the BIOS would upload this).
            for (int row = 0; row < 16; row++)
            {
                card.WritePlaneByte(2, (uint)(0x48 * 32 + row), 0xFF);
            }

            // BIOS-style direct text write: 'H' + bright-white attribute at B8000.
            card.WriteByte(AperB800 + 0, 0x48);
            card.WriteByte(AperB800 + 1, 0x0F);

            uint[]? buffer = card.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);
            Assert.That(card.IsGraphicsMode, Is.False);
            Assert.That(BufferContains(buffer!, 0xFFFFFFFFu), Is.True, "B8000 text did not render in CGA-compatible mode");
        }

        [Test]
        public void Cga_compatible_state_survives_reset()
        {
            IbmVgaCard card = CreateCard("VGA", cgaCompatiblePowerUp: true);
            card.Reset();

            // After reset the odd/even text path must still be engaged: a B8000 write
            // lands in plane 0.
            card.WriteByte(AperB800 + 0, (byte)'Z');
            Assert.That(card.ReadPlaneByte(0, 0), Is.EqualTo((byte)'Z'));
        }

        [Test]
        public void Crtc_count_semantics_columns_clamp_to_row_stride()
        {
            // A 6845-era BIOS programs Horizontal-Display-End as a COUNT (80 = 0x50) rather
            // than the VGA END-INDEX (79). With a 40-word (80-byte) row stride the displayed
            // column count must clamp to 80, not 81 — otherwise the extra column reads the
            // next row's first character and the screen shifts by one column.
            IbmVgaCard card = CreateCard("VGA", cgaCompatiblePowerUp: true);
            SetCrtc(card, (byte)VgaCrtcRegister.HorizontalDisplayEnd, 0x50); // count = 80
            SetCrtc(card, (byte)VgaCrtcRegister.Offset, 0x28);              // 40 words = 80 bytes
            SetCrtc(card, (byte)VgaCrtcRegister.MaximumScanLine, 7);

            card.GetDisplayBuffer();
            Assert.That(card.Capabilities.Width, Is.EqualTo(640), "expected 80 columns * 8 dots, not 81");
            Assert.That(card.Capabilities.VideoMode, Does.Contain("80x25"));
        }

        // ── Reset ────────────────────────────────────────────────────────────────────

        [Test]
        public void Reset_clears_planes_and_restores_defaults()
        {
            IbmVgaCard card = CreateCard();
            EnableChain4(card);
            card.WriteByte(AperA000, 0x77);

            card.Reset();

            Assert.That(card.ReadPlaneByte(0, 0), Is.EqualTo(0x00));
            Assert.That(card.IsChain4, Is.False);
            Assert.That(card.IsGraphicsMode, Is.False);
            Assert.That(card.WriteMode, Is.EqualTo(0));
        }

        // ── Monitor sense (Input Status 0 bit 4) ─────────────────────────────────────

        // The sense tables in IBM's VGA BIOS (PS/2 Display Adapter ROM, 1986-10-27), copied
        // from C000:0428-0477: red, green, blue loaded into DAC entry 0, then the sense bit
        // the BIOS requires (0x10 = set). Each table is the check for one monitor type.
        private static readonly byte[] IbmColourTable =
        {
            0x14, 0x14, 0x14, 0x10, 0x2D, 0x14, 0x14, 0x00, 0x14, 0x2D, 0x14, 0x00,
            0x14, 0x14, 0x2D, 0x00, 0x2D, 0x2D, 0x2D, 0x00,
        };

        private static readonly byte[] IbmMonochromeTable =
        {
            0x04, 0x12, 0x04, 0x10, 0x1E, 0x12, 0x04, 0x00, 0x04, 0x2D, 0x04, 0x00,
            0x04, 0x16, 0x15, 0x00, 0x00, 0x00, 0x00, 0x10,
        };

        private static readonly byte[] IbmNoMonitorTable =
        {
            0x04, 0x04, 0x04, 0x10, 0x10, 0x04, 0x04, 0x00, 0x04, 0x10, 0x04, 0x00,
            0x04, 0x04, 0x10, 0x00, 0x10, 0x10, 0x10, 0x00,
        };

        // Reads the sense bit the way IBM's BIOS does: PEL mask 0, DAC entry 0 loaded,
        // wait for the visible part of a line, read 3C2, keep bit 4.
        private static byte SenseFor(IbmVgaCard card, byte r6, byte g6, byte b6)
        {
            card.WritePort(DacPelMask, 0x00);
            SetDacEntry(card, 0, r6, g6, b6);
            int guard = 0;
            while ((card.ReadPort(Status1) & 0x01) != 0 && guard < 200_000)
            {
                card.Tick();
                guard++;
            }
            Assert.That(card.ReadPort(Status1) & 0x01, Is.EqualTo(0), "the raster never left blanking");
            return (byte)(card.ReadPort(MiscWrite) & 0x10);
        }

        private static void AssertTable(IbmVgaCard card, byte[] table, string name)
        {
            for (int i = 0; i < table.Length; i += 4)
            {
                Assert.That(SenseFor(card, table[i], table[i + 1], table[i + 2]), Is.EqualTo(table[i + 3]),
                    name + " entry " + (i / 4) + ": DAC 0 = " + table[i].ToString("X2") + "," + table[i + 1].ToString("X2") + "," + table[i + 2].ToString("X2"));
            }
        }

        [Test]
        public void Sense_ColourMonitor_PassesIbmBiosColourDetection()
        {
            IbmVgaCard card = CreateCard();
            card.Monitor = VgaMonitorType.Colour;

            // The BIOS's first test (C000:0454): 12h on all three lines must read set.
            Assert.That(SenseFor(card, 0x12, 0x12, 0x12), Is.EqualTo(0x10));
            AssertTable(card, IbmColourTable, "colour table");
        }

        [Test]
        public void Sense_MonochromeMonitor_FailsColourAndPassesIbmBiosMonochromeDetection()
        {
            IbmVgaCard card = CreateCard();
            card.Monitor = VgaMonitorType.Monochrome;

            Assert.That(SenseFor(card, 0x12, 0x12, 0x12), Is.EqualTo(0x00), "the colour test must fail on a mono monitor");
            // The BIOS's second test (C000:0450).
            Assert.That(SenseFor(card, 0x04, 0x12, 0x04), Is.EqualTo(0x10));
            AssertTable(card, IbmMonochromeTable, "monochrome table");
        }

        [Test]
        public void Sense_NoMonitor_FailsBothTestsAndPassesIbmBiosNoMonitorTable()
        {
            IbmVgaCard card = CreateCard();
            card.Monitor = VgaMonitorType.None;

            Assert.That(SenseFor(card, 0x12, 0x12, 0x12), Is.EqualTo(0x00), "the colour test must fail with no monitor");
            Assert.That(SenseFor(card, 0x04, 0x12, 0x04), Is.EqualTo(0x00), "the mono test must fail with no monitor");
            AssertTable(card, IbmNoMonitorTable, "no-monitor table");
        }

        [Test]
        public void Sense_DuringBlanking_ReadsSetBecauseTheLinesAreBlack()
        {
            IbmVgaCard card = CreateCard();
            card.WritePort(DacPelMask, 0x00);
            SetDacEntry(card, 0, 0x3F, 0x3F, 0x3F);
            int guard = 0;
            while ((card.ReadPort(Status1) & 0x01) == 0 && guard < 200_000)
            {
                card.Tick();
                guard++;
            }
            Assert.That(card.ReadPort(Status1) & 0x01, Is.EqualTo(1), "the raster never reached blanking");
            Assert.That(card.ReadPort(MiscWrite) & 0x10, Is.EqualTo(0x10));
        }

        // ── I/O address select (misc output bit 0) ──────────────────────────────────

        [Test]
        public void IoAddressSelect_OnlyTheSelectedCrtcPortSetAnswers()
        {
            IbmVgaCard card = CreateCard();

            // Bit 0 clear: the CRT controller is at 3B4h/3B5h; 3D4h/3D5h belong to nobody.
            card.WritePort(MiscWrite, 0x62);
            card.WritePort(0x3B4, 0x0F);
            card.WritePort(0x3B5, 0x1A);
            card.WritePort(CrtcIndex, 0x0F);
            card.WritePort(CrtcData, 0x25);
            Assert.That(card.ReadPort(CrtcData), Is.EqualTo(0xFF), "the colour CRTC port floats when the mono set is selected");
            Assert.That(card.ReadPort(Status1), Is.EqualTo(0xFF), "3DA floats when the mono set is selected");
            card.WritePort(0x3B4, 0x0F);
            Assert.That(card.ReadPort(0x3B5), Is.EqualTo(0x1A), "the write through 3D5h did not reach the CRTC");

            // Bit 0 set: the CRT controller moves to 3D4h/3D5h.
            card.WritePort(MiscWrite, 0x63);
            card.WritePort(CrtcIndex, 0x0F);
            Assert.That(card.ReadPort(CrtcData), Is.EqualTo(0x1A));
            Assert.That(card.ReadPort(0x3B5), Is.EqualTo(0xFF), "the mono CRTC port floats when the colour set is selected");
        }

        [Test]
        public void Sleeping_card_skips_only_clocks_that_change_nothing_and_steps_like_a_card_clocked_every_time()
        {
            IbmVgaCard everyClock = CreateCard();
            IbmVgaCard sleeper = CreateCard();
            SchedulerTick one = new SchedulerTick(0, 0);

            // Two whole frames, so the frame wrap and both retrace edges are crossed twice.
            int clocksLeft = 2 * 525 * 100;
            int calls = 0;
            while (clocksLeft > 0)
            {
                long skip = sleeper.ClocksUntilWork();
                Assert.That(skip, Is.LessThan(IWakeableDevice.NoWorkUntilWoken), "the raster never runs out of work");
                int batch = (int)skip + 1;
                if (batch > clocksLeft) batch = clocksLeft;

                // The card called on every clock must show no change on any skipped clock.
                byte before = everyClock.PeekPort(Status1);
                for (int i = 0; i < batch - 1; i++)
                {
                    everyClock.Clock(in one);
                    Assert.That(everyClock.PeekPort(Status1), Is.EqualTo(before),
                        $"a skipped clock changed the status byte (call {calls}, clock {i + 1} of {batch})");
                }
                everyClock.Clock(in one);

                sleeper.Clock(new SchedulerTick(0, 0, batch));
                Assert.That(sleeper.PeekPort(Status1), Is.EqualTo(everyClock.PeekPort(Status1)),
                    $"after call {calls} the sleeping card reads differently from the card clocked every time");
                clocksLeft -= batch;
                calls++;
            }

            // Two edges per line plus the retrace edges: far fewer calls than clocks.
            Assert.That(calls, Is.LessThan(2 * 525 * 3), "the card slept between edges");
        }

        [Test]
        public void Port_reads_and_peeks_wake_the_card()
        {
            IbmVgaCard card = CreateCard();
            int wakes = 0;
            card.AttachWake(() => wakes++, 3_146_000.0);

            card.ReadPort(Status1);
            Assert.That(wakes, Is.EqualTo(1), "a status read brings the raster counter up to date first");
            card.PeekPort(Status1);
            Assert.That(wakes, Is.EqualTo(2), "a debug peek brings it up to date as well");
            card.ReadPort(MiscWrite);   // a read of 3C2 is Input Status 0, the sense line
            Assert.That(wakes, Is.EqualTo(3), "every port read wakes the card, including the sense-line read");
        }
    }
}
