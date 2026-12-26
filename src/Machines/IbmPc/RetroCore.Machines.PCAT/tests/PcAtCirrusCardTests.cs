//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Chips.Cirrus;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The Cirrus Logic CL-GD5428 video card (card <c>gd5428</c>) on the PC/AT: picked in place of
    /// the VGA card, one video card at a time, and Cirrus Logic's own video BIOS 1.41 posting on
    /// it.
    /// </summary>
    /// <remarks>
    /// These tests need the Cirrus BIOS file SVGA141.ROM in the PC/AT ROM folder (or a folder
    /// under it), where the card looks for it.
    /// </remarks>
    [TestFixture]
    public class PcAtCirrusCardTests
    {
        // The VGA Sequencer index and data ports, and the colour CRTC's.
        private const ushort SeqIndex = 0x3C4;
        private const ushort SeqData = 0x3C5;
        private const ushort CrtcIndex = 0x3D4;
        private const ushort CrtcData = 0x3D5;

        // What the AMI BIOS of the CS4031 board writes first, through INT 10h. The Cirrus BIOS 1.41
        // writes no banner of its own: its start-up code (image offset 4E31h) prints the text at
        // 0039h only when the image's byte 0FB2h is not 0, and in SVGA141.ROM it is 0 (read
        // 2026-11-18).
        private const string AmiBanner = "AMIBIOS (C)1992 American Megatrends";

        /// <summary>
        /// The catalogue finds the card: 16-bit, a video card, with the video BIOS as its ROM.
        /// </summary>
        [Test]
        public void Catalogue_FindsTheCirrusCard()
        {
            IsaCardCatalogue catalogue = new IsaCardCatalogue();
            catalogue.Scan(typeof(CirrusGd5428Card).Assembly);

            IsaCardInfo? info = catalogue.Find("gd5428");
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Identity.Width, Is.EqualTo(IsaSlotWidth.Bits16));
            Assert.That(info.Identity.OnlyOneKind, Is.EqualTo("video card"));
            Assert.That(info.Identity.WasOnBoard, Is.False);
            Assert.That(info.Roms.Length, Is.EqualTo(1));
            Assert.That(info.Roms[0].Files[0], Is.EqualTo("SVGA141.ROM"), "version 1.41 is the default");
            Assert.That(catalogue.Find("vga")!.Identity.OnlyOneKind, Is.EqualTo("video card"));
        }

        /// <summary>
        /// <c>--isa5=gd5428</c> puts the Cirrus card where the VGA card was, and the VGA card is
        /// not moved to another slot: the Cirrus chip is the machine's screen, answers with its chip
        /// ID, and its 32 KB BIOS is at C0000h.
        /// </summary>
        [TestCase(typeof(PcAt386Machine))]
        [TestCase(typeof(PcAt486Cs4031Machine))]
        public void CirrusInSlot5_ReplacesTheVgaCard(Type model)
        {
            PcAtMachineBase machine = (PcAtMachineBase)Activator.CreateInstance(model)!;
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa5=gd5428" });

                Assert.That(machine.CardSetupProblems(), Is.Empty);
                Assert.That(machine.Isa.CardIn(5), Is.InstanceOf<CirrusGd5428Card>());
                for (int slot = 1; slot <= machine.Isa.SlotCount; slot++)
                {
                    Assert.That(machine.Isa.CardIn(slot), Is.Not.InstanceOf<VgaDisplayAdapterCard>(), "the VGA card is not put back in slot " + slot);
                }
                Assert.That(machine.Video, Is.SameAs(machine.CirrusChip));
                Assert.That(((IGraphicsMachine)machine).Display, Is.SameAs(machine.CirrusChip));

                // TRM D1-18: unlock with SR6 = 12h, then CR27 bits 7:2 = 100110.
                machine.Bus.WriteIO(SeqIndex, 0x06);
                machine.Bus.WriteIO(SeqData, 0x12);
                Assert.That(machine.Bus.ReadIO(SeqData), Is.EqualTo(0x12));
                machine.Bus.WriteIO(CrtcIndex, 0x27);
                Assert.That(machine.Bus.ReadIO(CrtcData) >> 2, Is.EqualTo(0x26));

                Assert.That(machine.Bus.ReadMemory(0xC0000), Is.EqualTo(0x55));
                Assert.That(machine.Bus.ReadMemory(0xC0001), Is.EqualTo(0xAA));
                Assert.That(machine.Bus.ReadMemory(0xC0002), Is.EqualTo(0x40), "64 blocks of 512 bytes");
                Assert.That(machine.Rtc.ReadRegisterDirect(0x14) & 0x30, Is.EqualTo(0x00), "CMOS: an EGA/VGA adapter with its own BIOS");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A whole card list of version 2 (written before the video card was a card) gets the
        /// VGA card back only when it names no video card: one that names the Cirrus card keeps
        /// it, and no VGA card is added.
        /// </summary>
        [Test]
        public void OldWholeListWithTheCirrusCard_DoesNotGetTheVgaCardBack()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(new[]
                {
                    "--isa-list=2", "--isa1=serial,port=COM1", "--isa2=ne2000,irq=2", "--isa3=parallel", "--isa4=empty",
                    "--isa5=gd5428", "--isa6=atdisk", "--isa7=serial,port=COM2", "--isa8=ide2",
                });

                Assert.That(machine.CardSetupProblems(), Is.Empty);
                Assert.That(machine.Isa.CardIn(5), Is.InstanceOf<CirrusGd5428Card>());
                Assert.That(machine.Isa.CardIn(4), Is.Null, "the VGA card did not come back in the free slot");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A second video card is refused with a problem in plain words: the VGA card is in slot
        /// 5, so the Cirrus card asked for slot 4 stays out, and the VGA stays the screen.
        /// </summary>
        [Test]
        public void SecondVideoCard_IsRefused()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa-list=3", "--isa4=gd5428" });

                Assert.That(machine.Isa.CardIn(4), Is.Null);
                Assert.That(machine.Isa.CardIn(5), Is.InstanceOf<VgaDisplayAdapterCard>());
                IReadOnlyList<string> problems = machine.CardSetupProblems();
                Assert.That(problems.Count, Is.EqualTo(1));
                Assert.That(problems[0], Does.Contain("slot 5 is also a video card"));
                Assert.That(machine.Video, Is.Not.SameAs(machine.CirrusChip));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The card refuses a ROM that is not a 32 KB option ROM: one of the two 16 KB halves of
        /// a ROM kept as even and odd bytes, and a 32 KB image whose bytes do not add up to 0.
        /// </summary>
        [Test]
        public void CardRefusesAnImageThatIsNotAnOptionRom()
        {
            Assert.That(CirrusGd5428Card.CheckBiosImage(new byte[0x4000]), Does.Contain("32768 bytes"));
            byte[] image = new byte[0x8000];
            image[0] = 0x55;
            image[1] = 0xAA;
            image[2] = 0x40;
            Assert.That(CirrusGd5428Card.CheckBiosImage(image), Does.Contain("add up to"));
            image[3] = (byte)(0x100 - ((0x55 + 0xAA + 0x40) & 0xFF));
            Assert.That(CirrusGd5428Card.CheckBiosImage(image), Is.Null);
        }

        /// <summary>
        /// Cirrus Logic's video BIOS 1.41 posts on the card: the AMI BIOS of the CS4031 board
        /// finds it at C0000h and calls it; it hooks INT 10h into its own segment and sets mode 3;
        /// the AMI BIOS's text then goes onto the screen through it, and the chip shows it (the
        /// frame is the VGA's 80 x 25 text picture with lit pixels).
        /// </summary>
        [Test]
        public void CirrusBios141_Posts_AndSetsTheTextMode()
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa5=gd5428" });
                Assert.That(machine.CardSetupProblems(), Is.Empty);
                machine.Reset();

                string screen = AmiCs4031Setup.RunUntil(machine, AmiBanner, 300);
                Assert.That(screen, Does.Contain(AmiBanner), "the board's text on the screen:\n" + screen);

                // INT 10h (vector at 0:0040h) points into the video BIOS at segment C000h.
                int int10Segment = machine.Bus.ReadMemory(0x42) | (machine.Bus.ReadMemory(0x43) << 8);
                Assert.That(int10Segment, Is.EqualTo(0xC000), "the Cirrus BIOS took INT 10h");
                // BIOS data area 0040:0049h, the current video mode.
                Assert.That(machine.Bus.ReadMemory(0x449), Is.EqualTo(0x03), "mode 3, 80 x 25 colour text");

                CirrusGd5428 chip = machine.CirrusChip;
                uint[]? frame = chip.GetDisplayBuffer();
                Assert.That(frame, Is.Not.Null);
                Assert.That(chip.Capabilities.VideoMode, Is.EqualTo("VGA 80x25 text"), "the chip shows the 80 x 25 text picture");
                Assert.That(LitPixels(frame!), Is.GreaterThan(500), "the text is drawn, not a black screen");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The real Cirrus BIOS sets each extended mode of the manual's mode table (TRM appendix
        /// D1) through INT 10h function 00h, and the chip shows the picture that mode is: its
        /// size and its colours.
        /// </summary>
        [TestCase(0x5F, 640, 480, 8)]
        [TestCase(0x5C, 800, 600, 8)]
        [TestCase(0x60, 1024, 768, 8)]
        [TestCase(0x64, 640, 480, 16)]
        [TestCase(0x66, 640, 480, 16)]
        [TestCase(0x71, 640, 480, 24)]
        public void CirrusBios141_SetsAnExtendedMode_AndTheChipShowsIt(int mode, int width, int height, int depth)
        {
            PcAt486Cs4031Machine machine = PostedWithCirrus();
            try
            {
                CallInt10(machine, (ushort)mode);

                CirrusGd5428 chip = machine.CirrusChip;
                uint[]? frame = chip.GetDisplayBuffer();
                Assert.That(frame, Is.Not.Null);
                Assert.That(chip.Capabilities.Width, Is.EqualTo(width), chip.Capabilities.VideoMode);
                Assert.That(chip.Capabilities.Height, Is.EqualTo(height), chip.Capabilities.VideoMode);
                Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(depth), chip.Capabilities.VideoMode);
                Assert.That(machine.Bus.ReadMemory(0x449), Is.EqualTo(mode), "the BIOS data area holds the mode");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// In mode 5Fh (640 x 480, 256 colours) a byte written through the bank register lands
        /// on the screen at its pixel, drawn in the DAC colour the BIOS loaded for it.
        /// </summary>
        [Test]
        public void Mode5F_APixelWrittenThroughTheBank_IsOnTheScreen()
        {
            PcAt486Cs4031Machine machine = PostedWithCirrus();
            try
            {
                CallInt10(machine, 0x5F);
                // Pixel (100, 200) is byte 200 * 640 + 100 = 128100 = 1F464h: bank 1Fh (4 KB
                // steps, GR9), offset 464h in the window.
                uint address = 200u * 640u + 100u;
                machine.Bus.WriteIO(0x3CE, 0x09);
                machine.Bus.WriteIO(0x3CF, (byte)(address >> 12));
                machine.Bus.WriteMemory(0xA0000u + (address & 0xFFF), 0x0F);

                CirrusGd5428 chip = machine.CirrusChip;
                uint[] frame = chip.GetDisplayBuffer()!;
                Assert.That(chip.Capabilities.Width, Is.EqualTo(640));
                Assert.That(frame[200 * 640 + 100] & 0x00FFFFFFu, Is.EqualTo(0x00FFFFFFu), "colour 0Fh of the BIOS's palette is white");
                Assert.That(frame[200 * 640 + 101] & 0x00FFFFFFu, Is.EqualTo(0u), "the BIOS cleared the screen: the next pixel is black");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The Cirrus BIOS answers the VESA BIOS extension call 4F00h: AX = 004Fh and an
        /// information block that starts "VESA" with a mode list holding mode 101h (640 x 480,
        /// 256 colours) - the VESA BIOS Extension standard's layout.
        /// </summary>
        [Test]
        public void CirrusBios141_AnswersVesaInfo_WithMode101()
        {
            PcAt486Cs4031Machine machine = PostedWithCirrus();
            try
            {
                ushort ax = CallInt10(machine, 0x4F00);
                Assert.That(ax, Is.EqualTo(0x004F), "VESA function 00h");
                string signature = "";
                for (uint i = 0; i < 4; i++)
                {
                    signature += (char)machine.Bus.ReadMemory(0x700u + i);
                }
                Assert.That(signature, Is.EqualTo("VESA"));
                // Offset 0Eh: far pointer to the mode list, words ending in FFFFh.
                uint off = (uint)(machine.Bus.ReadMemory(0x70E) | (machine.Bus.ReadMemory(0x70F) << 8));
                uint seg = (uint)(machine.Bus.ReadMemory(0x710) | (machine.Bus.ReadMemory(0x711) << 8));
                uint list = (seg << 4) + off;
                bool has101 = false;
                for (uint i = 0; i < 128; i++)
                {
                    int mode = machine.Bus.ReadMemory(list + (i * 2)) | (machine.Bus.ReadMemory(list + (i * 2) + 1) << 8);
                    if (mode == 0xFFFF)
                    {
                        break;
                    }
                    has101 |= mode == 0x101;
                }
                Assert.That(has101, Is.True, "mode 101h in the list at " + seg.ToString("X4") + ":" + off.ToString("X4"));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// VESA function 4F02h with mode 101h sets 640 x 480 in 256 colours on the chip, and
        /// function 4F01h reports that mode's width, height and bits per pixel.
        /// </summary>
        [Test]
        public void CirrusBios141_VesaMode101_SetsAndDescribes640x480x8()
        {
            PcAt486Cs4031Machine machine = PostedWithCirrus();
            try
            {
                ushort ax = CallInt10(machine, 0x4F01, 0x101);
                Assert.That(ax, Is.EqualTo(0x004F), "VESA function 01h");
                // Mode info block: 12h width, 14h height, 19h bits per pixel.
                int width = machine.Bus.ReadMemory(0x712) | (machine.Bus.ReadMemory(0x713) << 8);
                int height = machine.Bus.ReadMemory(0x714) | (machine.Bus.ReadMemory(0x715) << 8);
                Assert.That(width, Is.EqualTo(640));
                Assert.That(height, Is.EqualTo(480));
                Assert.That(machine.Bus.ReadMemory(0x719), Is.EqualTo(8));

                ax = CallInt10(machine, 0x4F02, 0x101);
                Assert.That(ax, Is.EqualTo(0x004F), "VESA function 02h");
                CirrusGd5428 chip = machine.CirrusChip;
                chip.GetDisplayBuffer();
                Assert.That(chip.Capabilities.Width, Is.EqualTo(640), chip.Capabilities.VideoMode);
                Assert.That(chip.Capabilities.Height, Is.EqualTo(480), chip.Capabilities.VideoMode);
                Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(8), chip.Capabilities.VideoMode);
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The Cirrus BIOS's own inquiry calls (TRM appendix E1 section 3.2, INT 10h AH = 12h)
        /// answer from the chip: BL = 80h names the controller (18h = CL-GD5428, read by the BIOS
        /// from the chip ID register CR27), BL = 81h gives BIOS version 1.41 (AH = 01h, AL = 41h),
        /// BL = 85h the display memory in 64 KB units (16 for the card's 1 MB), and BL = A0h says
        /// a mode can be set.
        /// </summary>
        [Test]
        public void CirrusBios141_InquiryCalls_AnswerFromTheChip()
        {
            PcAt486Cs4031Machine machine = PostedWithCirrus();
            try
            {
                ushort ax = CallInt10(machine, 0x1200, 0x0080, out ushort bx);
                Assert.That(ax, Is.EqualTo(0x0018), "controller type CL-GD5428 (E1-8)");
                Assert.That(bx & 0xFF, Is.Not.EqualTo(0x80), "the BIOS read a silicon revision from CR27");

                ax = CallInt10(machine, 0x1200, 0x0081, out _);
                Assert.That(ax >> 8, Is.EqualTo(1), "major version");
                // The digits as hex digits: the E1-8 example (1.02 gives AL = 02) does not tell
                // the two apart; this BIOS answers 41h.
                Assert.That(ax & 0xFF, Is.EqualTo(0x41), "minor version 41");

                ax = CallInt10(machine, 0x1200, 0x0085, out _);
                Assert.That(ax & 0xFF, Is.EqualTo(16), "1 MB in 64 KB units (E1-9)");

                // BL = A0h with AL = mode: AH bit 0 says whether the mode can be set (E1-10).
                ax = CallInt10(machine, 0x125F, 0x00A0, out _);
                Assert.That((ax >> 8) & 1, Is.EqualTo(1), "mode 5Fh (640 x 480 x 256) is supported");
                ax = CallInt10(machine, 0x1271, 0x00A0, out _);
                Assert.That((ax >> 8) & 1, Is.EqualTo(1), "mode 71h (640 x 480 x 16M) fits in 1 MB");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The card with its second megabyte (card setting <c>memory=2M</c>) and Cirrus's BIOS
        /// 1.21 (<c>5428.bin</c>): the BIOS finds 2 MB on its own. At image offset 0819h it puts
        /// the chip in mode 74h's registers (SRF = B3h: the second bank on RAS1*; GRB = 20h,
        /// 16 KB bank steps; CR1B = 32h, the extended wrap), points bank GR9 at 1 MB (40h),
        /// writes AA55h there and reads it back (measured 2026-11-20). Then it says 2 MB through
        /// its inquiry call (E1-9: 32 units of 64 KB), offers mode 74h (1024 x 768 in 65536
        /// colours, 1.5 MB) and sets it. On the 1 MB card the read gives the data pins'
        /// pull-ups, so the same BIOS finds 1 MB and refuses mode 74h.
        /// </summary>
        [Test]
        public void CirrusBios121_FindsTheSecondMegabyte_AndOffers1024x768In65536Colours()
        {
            PcAt486Cs4031Machine machine = PostedWithCirrus("--isa5=gd5428,memory=2M", CirrusBiosFile(CirrusGd5428Card.BiosFile121));
            try
            {
                Assert.That(machine.CirrusChip.InstalledMemoryBytes, Is.EqualTo(2 * 1024 * 1024), "the card setting fitted 2 MB");
                ushort ax = CallInt10(machine, 0x1200, 0x0085, out _);
                Assert.That(ax & 0xFF, Is.EqualTo(32), "2 MB in 64 KB units (E1-9)");
                ax = CallInt10(machine, 0x1274, 0x00A0, out _);
                Assert.That((ax >> 8) & 1, Is.EqualTo(1), "mode 74h (1024 x 768 x 64K) fits in 2 MB");

                CallInt10(machine, 0x74);
                CirrusGd5428 chip = machine.CirrusChip;
                Assert.That(chip.GetDisplayBuffer(), Is.Not.Null);
                Assert.That(chip.Capabilities.Width, Is.EqualTo(1024), chip.Capabilities.VideoMode);
                Assert.That(chip.Capabilities.Height, Is.EqualTo(768), chip.Capabilities.VideoMode);
                Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(16), chip.Capabilities.VideoMode);
                Assert.That(chip.AddressedMemoryBytes, Is.EqualTo(2 * 1024 * 1024), "the BIOS put the second bank on RAS1* (SRF bit 7)");
            }
            finally
            {
                machine.Dispose();
            }

            machine = PostedWithCirrus("--isa5=gd5428", CirrusBiosFile(CirrusGd5428Card.BiosFile121));
            try
            {
                ushort ax = CallInt10(machine, 0x1200, 0x0085, out _);
                Assert.That(ax & 0xFF, Is.EqualTo(16), "the 1 MB card: 16 units of 64 KB");
                ax = CallInt10(machine, 0x1274, 0x00A0, out _);
                Assert.That((ax >> 8) & 1, Is.EqualTo(0), "mode 74h does not fit in 1 MB");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// Cirrus's BIOS 1.41 (the card's default) does not look for a second megabyte: its
        /// start-up sizes the memory only by the data bus width (image offset 070Dh, at most
        /// 1 MB in SR0A bits 4:3), and its own 2 MB test (image offset 075Eh, the same steps as
        /// 1.21's) is called from nowhere in the image (read 2026-11-20: no near call, jump or
        /// address word reaches it). So on the 2 MB card it says 1 MB and does not offer mode
        /// 74h, as it would on a real card.
        /// </summary>
        [Test]
        public void CirrusBios141_OnTheTwoMegabyteCard_SaysOneMegabyte()
        {
            PcAt486Cs4031Machine machine = PostedWithCirrus("--isa5=gd5428,memory=2M");
            try
            {
                ushort ax = CallInt10(machine, 0x1200, 0x0085, out _);
                Assert.That(ax & 0xFF, Is.EqualTo(16), "BIOS 1.41: 16 units of 64 KB");
                ax = CallInt10(machine, 0x1274, 0x00A0, out _);
                Assert.That((ax >> 8) & 1, Is.EqualTo(0), "BIOS 1.41 does not offer mode 74h");
                Assert.That(machine.CirrusChip.AddressedMemoryBytes, Is.EqualTo(1024 * 1024), "SRF bit 7 stays clear");
            }
            finally
            {
                machine.Dispose();
            }
        }
        /// <summary>
        /// The card setting is a card setting like any other: <c>memory</c> with the choices
        /// 1M (the default) and 2M, and a value it does not have is refused in plain words.
        /// </summary>
        [Test]
        public void MemorySetting_HasTwoChoices_AndRefusesOthers()
        {
            IsaJumperAttribute[] jumpers = IsaJumperSettings.GetJumpers(typeof(CirrusGd5428Card));
            Assert.That(jumpers.Length, Is.EqualTo(1));
            Assert.That(jumpers[0].Name, Is.EqualTo(CirrusGd5428Card.MemoryJumper));
            Assert.That(jumpers[0].Default, Is.EqualTo("1M"));
            Assert.That(jumpers[0].GetChoices(), Is.EqualTo(new[] { "1M", "2M" }));
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(CirrusGd5428Card));
            Assert.That(CirrusGd5428Card.MemoryBytes(settings), Is.EqualTo(1024 * 1024));
            settings.Set(CirrusGd5428Card.MemoryJumper, "2m");
            Assert.That(CirrusGd5428Card.MemoryBytes(settings), Is.EqualTo(2 * 1024 * 1024));
            ArgumentException? refused = Assert.Throws<ArgumentException>(() => settings.Set(CirrusGd5428Card.MemoryJumper, "4M"));
            Assert.That(refused!.Message, Does.Contain("1M, 2M"));
        }

        /// <summary>
        /// <c>--isa5=gd5428,memory=2M</c> (a machine argument, or a line of an .ini script) fits
        /// the second megabyte, and the machine writes the setting back in the arguments it saves;
        /// the card at its factory setting is written without it.
        /// </summary>
        [Test]
        public void MemorySetting_FromTheArguments_FitsTwoMegabytes_AndComesBackInTheArguments()
        {
            PcAt486Cs4031Machine machine = new PcAt486Cs4031Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa5=gd5428,memory=2M" });
                Assert.That(machine.CardSetupProblems(), Is.Empty);
                Assert.That(machine.CirrusChip.InstalledMemoryBytes, Is.EqualTo(2 * 1024 * 1024));
                Assert.That(machine.CurrentCardSetup().ToArgs(machine.CardCatalogue), Does.Contain("--isa5=gd5428,memory=2M"));
            }
            finally
            {
                machine.Dispose();
            }

            machine = new PcAt486Cs4031Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa5=gd5428" });
                Assert.That(machine.CirrusChip.InstalledMemoryBytes, Is.EqualTo(1024 * 1024));
                Assert.That(machine.CurrentCardSetup().ToArgs(machine.CardCatalogue), Does.Contain("--isa5=gd5428"));
            }
            finally
            {
                machine.Dispose();
            }
        }

        // A CS4031 board with the Cirrus card, run until the AMI BIOS has posted (it stops at its
        // CMOS prompt, waiting for a key with interrupts on).
        private static PcAt486Cs4031Machine PostedWithCirrus(string card = "--isa5=gd5428", string? biosFile = null)
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            machine.ConfigureFromArgs(biosFile == null ? new[] { card } : new[] { card, "--rom:gd5428.bios=" + biosFile });
            machine.Reset();
            string screen = AmiCs4031Setup.RunUntil(machine, "Press <F1>", 300);
            Assert.That(screen, Does.Contain("Press <F1>"), "the board did not finish its POST:\n" + screen);
            return machine;
        }

        // A Cirrus BIOS image in the PC/AT ROM folder (the folder the card searches), read only.
        private static string CirrusBiosFile(string name)
        {
            string path = Path.Combine(RetroCorePaths.GetMachineRomsRoot(typeof(PcAt386Machine)), "Cirrus-CL-GD5428-86Box-roms", name);
            Assert.That(File.Exists(path), Is.True, "missing " + path);
            return path;
        }

        // Runs PUSH CS / POP ES / MOV AX,ax / MOV BX,bx / MOV CX,bx / MOV DI,0700h / INT 10h /
        // JMP $ at 0000:0600h until INT 10h returns, and gives back AX. ES:DI points at the
        // buffer at 0000:0700h the VESA functions fill.
        private static ushort CallInt10(PcAt486Cs4031Machine machine, ushort ax, ushort bx = 0)
            => CallInt10(machine, ax, bx, out _);

        // As above, and gives back BX as INT 10h left it.
        private static ushort CallInt10(PcAt486Cs4031Machine machine, ushort ax, ushort bx, out ushort bxOut)
        {
            byte[] code =
            {
                0x0E, 0x07,
                0xB8, (byte)ax, (byte)(ax >> 8),
                0xBB, (byte)bx, (byte)(bx >> 8),
                0xB9, (byte)bx, (byte)(bx >> 8),
                0xBF, 0x00, 0x07,
                0xCD, 0x10,
                0xEB, 0xFE,
            };
            for (int i = 0; i < code.Length; i++)
            {
                machine.Bus.WriteMemory(0x600u + (uint)i, code[i]);
            }
            machine.Cpu80x86.Registers.State.CS = 0x0000;
            machine.Cpu80x86.Registers.State.CsBase = 0;
            machine.Cpu80x86.Registers.State.CsShadowSelector = 0;
            machine.Cpu80x86.Registers.State.EIP = 0x600;
            int guard = 0;
            while (machine.Cpu80x86.Registers.State.EIP != 0x610 || machine.Cpu80x86.Registers.State.CS != 0)
            {
                machine.Run(1000);
                Assert.That(++guard, Is.LessThan(20_000), "INT 10h did not return to 0000:0610");
            }
            bxOut = (ushort)machine.Cpu80x86.Registers.State.EBX;
            return (ushort)machine.Cpu80x86.Registers.State.EAX;
        }

        // The pixels of a frame that are not black.
        private static int LitPixels(uint[] frame)
        {
            int lit = 0;
            for (int i = 0; i < frame.Length; i++)
            {
                if ((frame[i] & 0x00FFFFFFu) != 0) lit++;
            }
            return lit;
        }
    }
}
