//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Ibm.Video;
using NUnit.Framework;

namespace RetroCore.Chips.Ibm.Tests
{
    [TestFixture]
    public class IbmPcVideoCardTests
    {
        private const uint MdaCrtcIndex = 0x3B4;
        private const uint MdaCrtcData = 0x3B5;
        private const uint MdaModeControl = 0x3B8;
        private const uint MdaStatus = 0x3BA;
        private const uint MdaVramBase = 0xB0000;

        /// <summary>64 KB of fake video RAM (0xB0000-0xBFFFF) wired to the card's read callback.</summary>
        private static byte[] WireVram(IbmPcVideoCard card, uint vramBase)
        {
            byte[] vram = new byte[0x10000];
            card.OnReadMemory += (uint address, out byte value) =>
            {
                uint index = address - vramBase;
                value = index < vram.Length ? vram[index] : (byte)0;
            };
            return vram;
        }

        private static void SetCrtc(IbmPcVideoCard card, uint indexPort, uint dataPort, byte reg, byte value)
        {
            card.WritePort(indexPort, reg);
            card.WritePort(dataPort, value);
        }

        private static bool BufferContains(uint[] buffer, uint argb)
        {
            for (int i = 0; i < buffer.Length; i++)
                if (buffer[i] == argb)
                    return true;
            return false;
        }

        [Test]
        public void Mda_construction_sets_ports_and_vram_base()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Mda);
            Assert.That(card.IsMda, Is.True);
            Assert.That(card.StartPort, Is.EqualTo(0x3B0u));
            Assert.That(card.EndPort, Is.EqualTo(0x3BFu));
            Assert.That(card.VideoRamBase, Is.EqualTo(0xB0000u));
            Assert.That(card.Crtc, Is.Not.Null);
        }

        [Test]
        public void Cga_construction_sets_ports_and_vram_base()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Cga);
            Assert.That(card.IsMda, Is.False);
            Assert.That(card.StartPort, Is.EqualTo(0x3D0u));
            Assert.That(card.EndPort, Is.EqualTo(0x3DFu));
            Assert.That(card.VideoRamBase, Is.EqualTo(0xB8000u));
        }

        [Test]
        public void IsMappedPort_covers_the_16_port_window()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Mda);
            Assert.That(card.IsMappedPort(0x3B0), Is.True);
            Assert.That(card.IsMappedPort(0x3BF), Is.True);
            Assert.That(card.IsMappedPort(0x3C0), Is.False);
            Assert.That(card.IsMappedPort(0x3AF), Is.False);
        }

        [Test]
        public void Crtc_index_data_ports_forward_to_the_owned_6845()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Mda);
            // Program the cursor address (R14 high, R15 low) through the card's ports.
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 14, 0x12);
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 15, 0x34);
            Assert.That(card.Crtc.CursorAddress, Is.EqualTo(0x1234));
        }

        [Test]
        public void Crtc_data_port_reads_back_and_peek_matches_read()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Mda);
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 14, 0x12);

            // Select R14 then read/peek the data port.
            card.WritePort(MdaCrtcIndex, 14);
            Assert.That(card.ReadPort(MdaCrtcData), Is.EqualTo(0x12));
            Assert.That(card.PeekPort(MdaCrtcData), Is.EqualTo(0x12));
        }

        [Test]
        public void ModeControl_graphics_bit_switches_mode_and_capabilities()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Cga);
            Assert.That(card.IsGraphicsMode, Is.False);

            card.WritePort(0x3D8, 0x02); // graphics-mode bit
            Assert.That(card.IsGraphicsMode, Is.True);
            Assert.That(card.Capabilities.Width, Is.EqualTo(320), "320x200 is the default CGA graphics resolution");
            Assert.That(card.Capabilities.Height, Is.EqualTo(200));
        }

        [Test]
        public void Status_register_retrace_bit_is_driven_by_the_crtc()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Mda);
            // Minimal timing: 4-char line (R0=3), 2 displayed (R1=2), 1 row.
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 0, 3);  // horizontal total
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 1, 2);  // horizontal displayed
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 4, 1);  // vertical total
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 6, 1);  // vertical displayed
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 9, 0);  // 1 scanline per row

            bool seenSet = false;
            bool seenClear = false;
            for (int i = 0; i < 64; i++)
            {
                byte status = card.ReadPort(MdaStatus);
                bool bit0 = (status & (byte)VideoStatusBits.RetraceOrBlanking) != 0;
                seenSet |= bit0;
                seenClear |= !bit0;
                card.Tick();
            }

            Assert.That(seenSet, Is.True, "retrace/blanking bit should assert during the line");
            Assert.That(seenClear, Is.True, "retrace/blanking bit should clear during active display");
        }

        [Test]
        public void Mda_text_blank_screen_has_no_foreground_pixels()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Mda);
            byte[] vram = WireVram(card, MdaVramBase);
            // Park the hardware cursor off-screen (R14/R15 = 0x3FFF) so the only pixels come from glyphs.
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 14, 0x3F);
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 15, 0xFF);
            // Fill the 80x25 text page with spaces, normal attribute.
            for (int i = 0; i < 80 * 25; i++)
            {
                vram[i * 2] = 0x20;     // space
                vram[i * 2 + 1] = 0x07; // light grey on black
            }

            uint[]? buffer = card.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);
            Assert.That(buffer!.Length, Is.EqualTo(720 * 350));
            Assert.That(BufferContains(buffer, 0xFF008800u), Is.False, "spaces should produce no foreground pixels");
        }

        [Test]
        public void Mda_text_renders_character_foreground_pixels()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Mda);
            byte[] vram = WireVram(card, MdaVramBase);
            for (int i = 0; i < 80 * 25; i++)
            {
                vram[i * 2] = 0x20;
                vram[i * 2 + 1] = 0x07;
            }
            // Put 'A' at the top-left cell.
            vram[0] = 0x41;
            vram[1] = 0x07;

            uint[]? buffer = card.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);
            Assert.That(BufferContains(buffer!, 0xFF008800u), Is.True, "'A' should render dim-green foreground pixels");
        }

        [Test]
        public void Cga_640x200_graphics_renders_set_bits_as_white()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Cga);
            byte[] vram = WireVram(card, 0xB8000);
            card.WritePort(0x3D8, 0x02 | 0x10); // graphics + 640x200 high-res
            vram[0] = 0xFF;                      // first 8 pixels all on

            uint[]? buffer = card.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);
            Assert.That(buffer!.Length, Is.EqualTo(640 * 200));
            Assert.That(buffer[0], Is.EqualTo(0xFFFFFFFFu), "a set bit in 640x200 mode is white");
        }

        [Test]
        public void SetActive_toggles_capability_flag()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Mda);
            card.SetActive(false);
            Assert.That(card.Capabilities.IsActive, Is.False);
            card.SetActive(true);
            Assert.That(card.Capabilities.IsActive, Is.True);
        }

        [Test]
        public void Reset_returns_to_text_mode()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Cga);
            card.WritePort(0x3D8, 0x02);
            Assert.That(card.IsGraphicsMode, Is.True);

            card.Reset();
            Assert.That(card.IsGraphicsMode, Is.False);
        }

        [Test]
        public void Vsync_event_fires_and_sets_new_frame_flag()
        {
            IbmPcVideoCard card = new IbmPcVideoCard(PcVideoAdapter.Mda);
            int vsyncRising = 0;
            card.OnVsync += active => { if (active) vsyncRising++; };

            // Program a tiny full frame so the CRTC completes a field quickly.
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 0, 3); // horizontal total
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 1, 2); // horizontal displayed
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 4, 1); // vertical total (2 rows)
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 6, 1); // vertical displayed
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 7, 1); // vsync position
            SetCrtc(card, MdaCrtcIndex, MdaCrtcData, 9, 0); // 1 scanline per row

            for (int i = 0; i < 256; i++)
                card.Tick();

            Assert.That(vsyncRising, Is.GreaterThan(0), "the CRTC should drive at least one VSYNC");
            Assert.That(card.GetDisplayStatistics().FrameCount, Is.GreaterThan(0));
        }
    }
}
