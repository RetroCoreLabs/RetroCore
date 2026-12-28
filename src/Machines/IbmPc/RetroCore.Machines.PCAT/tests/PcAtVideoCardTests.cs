//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The PC/AT's video card (ISA design phase 3, the last of it, 2026-11-18): the VGA chip on
    /// a card (card <c>vga</c>) in slot 5 of the default card set, with its ports 3B0h-3DFh, its
    /// display memory A0000h-BFFFFh and the model's video BIOS at C0000h going on the bus through
    /// the slot; a screen of plain words when no video card is fitted; and the card given back to
    /// a card list written before it was a card.
    /// </summary>
    [TestFixture]
    public class PcAtVideoCardTests
    {
        // The VGA Sequencer index port: a write is read back as written (bits 0-2 here).
        private const ushort SequencerIndex = 0x3C4;

        /// <summary>
        /// The catalogue finds the card as an 8-bit card that was on the board until list version 3,
        /// with no jumpers.
        /// </summary>
        [Test]
        public void Catalogue_FindsTheVideoCard()
        {
            IsaCardCatalogue catalogue = new IsaCardCatalogue();
            catalogue.Scan(typeof(VgaDisplayAdapterCard).Assembly);

            IsaCardInfo? info = catalogue.Find("vga");
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Identity.Name, Is.EqualTo("IBM PS/2 Display Adapter (VGA)"));
            Assert.That(info.Identity.Width, Is.EqualTo(IsaSlotWidth.Bits8));
            Assert.That(info.Identity.WasOnBoard, Is.True);
            Assert.That(info.Identity.NamedFromListVersion, Is.EqualTo(3));
            Assert.That(info.Jumpers.Length, Is.EqualTo(0));
        }

        /// <summary>
        /// A new machine has the video card in slot 5; the VGA answers at its ports and its
        /// display memory, and it is the machine's screen.
        /// </summary>
        [TestCase(typeof(PcAt286Machine))]
        [TestCase(typeof(PcAt386Machine))]
        [TestCase(typeof(PcAt486Cs4031Machine))]
        public void NewMachine_HasTheVideoCardInSlot5_AndTheVgaAnswers(Type model)
        {
            PcAtMachineBase machine = (PcAtMachineBase)Activator.CreateInstance(model)!;
            try
            {
                Assert.That(machine.Isa.CardIn(5), Is.InstanceOf<VgaDisplayAdapterCard>());
                Assert.That(((IGraphicsMachine)machine).Display, Is.SameAs(machine.Video));

                machine.Bus.WriteIO(SequencerIndex, 0x02);
                Assert.That(machine.Bus.ReadIO(SequencerIndex) & 0x07, Is.EqualTo(0x02), "the Sequencer index port holds what was written");

                // The CGA-compatible text window at B8000: a character written reads back.
                machine.Bus.WriteMemory(0xB8000, 0x41);
                Assert.That(machine.Bus.ReadMemory(0xB8000), Is.EqualTo(0x41), "display memory answers at B8000h");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// With the video card taken out the ports and the display memory float (FFh), and the
        /// machine's screen is a notice in plain words, with lit pixels, not the VGA's. Put back,
        /// the VGA is the screen again.
        /// </summary>
        [TestCase(typeof(PcAt386Machine))]
        [TestCase(typeof(PcAt486Cs4031Machine))]
        public void NoVideoCard_PortsAndMemoryFloat_AndTheScreenSaysSo(Type model)
        {
            PcAtMachineBase machine = (PcAtMachineBase)Activator.CreateInstance(model)!;
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa5=empty" });

                IDisplayChip screen = ((IGraphicsMachine)machine).Display;
                Assert.That(machine.Isa.CardIn(5), Is.Null);
                Assert.That(screen, Is.Not.SameAs(machine.Video));
                Assert.That(machine.Bus.ReadIO(SequencerIndex), Is.EqualTo(0xFF), "no card answers at 3C4h");
                Assert.That(machine.Bus.ReadMemory(0xB8000), Is.EqualTo(0xFF), "no card answers at B8000h");
                Assert.That(LitPixels(screen), Is.GreaterThan(0), "the notice is painted, not black");

                machine.ConfigureFromArgs(new[] { "--isa5=vga" });
                Assert.That(((IGraphicsMachine)machine).Display, Is.SameAs(machine.Video));
                Assert.That(machine.Bus.ReadIO(SequencerIndex), Is.Not.EqualTo(0xFF));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The picture size in the machine list is that of the 80 x 25 text the BIOS starts with, the
        /// same for all models because they have the same video card.
        /// </summary>
        [Test]
        public void TheSizeInTheMachineList_IsTheTextTheBiosStartsWith()
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            try
            {
                string screen = AmiCs4031Setup.RunUntil(machine, "Press <F1>", 300);
                Assert.That(screen, Does.Contain("Press <F1>"), "the board did not finish its POST:\n" + screen);
                machine.Video.GetDisplayBuffer();    // the size follows the picture that is drawn
                DisplayCapabilities picture = machine.Video.Capabilities;

                Type[] models = { typeof(PcAt286Machine), typeof(PcAt386Machine), typeof(PcAt486Machine), typeof(PcAt486Cs4031Machine) };
                for (int i = 0; i < models.Length; i++)
                {
                    MachineAttribute text = models[i].GetCustomAttribute<MachineAttribute>(false)!;
                    Assert.That((text.ScreenWidth, text.ScreenHeight), Is.EqualTo((picture.Width, picture.Height)), models[i].Name);
                }
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The 386's video BIOS (the model's vgabios ROM slot) is on the bus at C0000h through the
        /// card, byte for byte, and goes when the card goes; the CMOS equipment byte says EGA/VGA
        /// (bits 5-4 = 00), as before the VGA was a card.
        /// </summary>
        [Test]
        public void VideoBios_IsAtC0000_ThroughTheCard()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                byte[] image = VideoBiosOf(machine);
                Assert.That(image.Length, Is.GreaterThan(0), "this test needs the 386's video BIOS file (vgabios slot) in the PCAT ROMs folder");

                Assert.That(machine.Bus.ReadMemory(0xC0000), Is.EqualTo(0x55));
                Assert.That(machine.Bus.ReadMemory(0xC0001), Is.EqualTo(0xAA));
                Assert.That(machine.Bus.ReadMemory((uint)(0xC0000 + image.Length - 1)), Is.EqualTo(image[image.Length - 1]));
                Assert.That(machine.Rtc.ReadRegisterDirect(0x14) & 0x30, Is.EqualTo(0x00), "CMOS: an EGA/VGA adapter with its own BIOS");

                machine.ConfigureFromArgs(new[] { "--isa5=empty" });
                Assert.That(machine.Bus.ReadMemory(0xC0000), Is.EqualTo(0xFF), "the ROM left with the card");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The same on the CS4031 board, where the card's ROM and memory are reached through the
        /// chipset: the first bytes of the video BIOS read at C0000h.
        /// </summary>
        [Test]
        public void VideoBios_IsAtC0000_OnTheChipsetBoard()
        {
            PcAt486Cs4031Machine machine = new PcAt486Cs4031Machine();
            try
            {
                byte[] image = VideoBiosOf(machine);
                Assert.That(image.Length, Is.GreaterThan(0), "this test needs the CS4031 model's video BIOS file (vgabios slot) in the PCAT ROMs folder");

                Assert.That(machine.Bus.ReadMemory(0xC0000), Is.EqualTo(image[0]));
                Assert.That(machine.Bus.ReadMemory(0xC0001), Is.EqualTo(image[1]));
                Assert.That(machine.Bus.ReadMemory(0xC0002), Is.EqualTo(image[2]));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The 286 has no video BIOS (its system BIOS drives the chip as a CGA card): the card
        /// goes in with no ROM, C0000h floats, and the CMOS keeps CGA 80x25 (bits 5-4 = 10).
        /// </summary>
        [Test]
        public void The286_HasNoVideoBios()
        {
            PcAt286Machine machine = new PcAt286Machine();
            try
            {
                Assert.That(machine.Isa.CardIn(5), Is.InstanceOf<VgaDisplayAdapterCard>());
                Assert.That(machine.Bus.ReadMemory(0xC0000), Is.EqualTo(0xFF));
                Assert.That(machine.Rtc.ReadRegisterDirect(0x14) & 0x30, Is.EqualTo(0x20));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A card list written before the video card was a card (version 2, or no version) that
        /// names no video card gets it back in slot 5; one of version 3 is kept as written.
        /// </summary>
        [Test]
        public void OlderLists_GetTheVideoCardBack_Version3IsKeptAsWritten()
        {
            string[] list =
            {
                "--isa1=serial", "--isa2=ne2000,irq=2", "--isa3=parallel", "--isa4=empty", "--isa5=empty",
                "--isa6=atdisk", "--isa7=serial,port=COM2", "--isa8=ide2",
            };
            Assert.That(CardInSlot5After("--isa-list=2", list), Is.InstanceOf<VgaDisplayAdapterCard>(), "version 2");
            Assert.That(CardInSlot5After(null, list), Is.InstanceOf<VgaDisplayAdapterCard>(), "no version");
            Assert.That(CardInSlot5After("--isa-list=3", list), Is.Null, "version 3");
        }

        /// <summary>
        /// A saved list of version 2 with no video card reads back with it in slot 5; the same
        /// entries of version 3 read back without it.
        /// </summary>
        [Test]
        public void SavedList_Version2_GetsTheVideoCardBack()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                List<IsaSlotEntry> saved = new List<IsaSlotEntry>
                {
                    new IsaSlotEntry { Slot = 1, Card = "serial" },
                    new IsaSlotEntry { Slot = 6, Card = "atdisk" },
                };
                List<string> problems = new List<string>();

                IsaCardSetup two = IsaCardSetup.FromEntries(machine, saved, 2, problems);
                IsaCardSetup three = IsaCardSetup.FromEntries(machine, saved, 3, problems);

                Assert.That(problems, Is.Empty);
                Assert.That(two.CardIn(5), Is.EqualTo("vga"));
                Assert.That(two.IsEmpty(8), Is.True, "a version-2 list keeps its disk cards as written");
                Assert.That(three.IsEmpty(5), Is.True);
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A second video card is left out with a problem in plain words: the machine has one
        /// VGA chip.
        /// </summary>
        [Test]
        public void SecondVideoCard_IsLeftOut_WithAProblem()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa4=vga" });

                Assert.That(machine.Isa.CardIn(4), Is.Null);
                Assert.That(machine.Isa.CardIn(5), Is.InstanceOf<VgaDisplayAdapterCard>());
                IReadOnlyList<string> problems = machine.CardSetupProblems();
                Assert.That(problems.Count, Is.EqualTo(1));
                Assert.That(problems[0], Does.Contain("one VGA chip"));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// Moved to another slot with the card list, the card takes the VGA and its BIOS along.
        /// </summary>
        [Test]
        public void VideoCard_MovedToSlot4_StillAnswers()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa5=empty", "--isa4=vga" });

                Assert.That(machine.Isa.CardIn(4), Is.InstanceOf<VgaDisplayAdapterCard>());
                Assert.That(machine.Isa.CardIn(5), Is.Null);
                Assert.That(machine.Bus.ReadMemory(0xC0000), Is.EqualTo(0x55));
                machine.Bus.WriteIO(SequencerIndex, 0x01);
                Assert.That(machine.Bus.ReadIO(SequencerIndex) & 0x07, Is.EqualTo(0x01));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// With the video card in the default set the eight slots hold seven cards, so the older
        /// serial-ports=4 setting has no slot for COM4: COM3 goes in the free slot and COM4 is left
        /// out with a problem in plain words (Ronny's decision of 2026-11-18: start with what fits
        /// and name what was left out; until then the setting was refused). With a card taken out
        /// first both fit.
        /// </summary>
        [Test]
        public void SerialPorts4_WithEverySlotNeeded_FitsCom3_AndNamesCom4()
        {
            PcAt286Machine machine = new PcAt286Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--serial-ports=4" });
                Assert.That(machine.CardSetupProblems()[0], Does.Contain("COM4 was left out"));
                Assert.That(machine.Isa.CardIn(4), Is.InstanceOf<PcSerialCard>(), "COM3 in the free slot");
                Assert.That(machine.SerialPortCount, Is.EqualTo(3));

                machine.ConfigureFromArgs(new[] { "--isa2=empty" });
                machine.ConfigureFromArgs(new[] { "--serial-ports=4" });
                Assert.That(machine.SerialPortCount, Is.EqualTo(4));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The card list window's details line for the video card names its BIOS.
        /// </summary>
        [Test]
        public void CardDetails_NameTheVideoBios()
        {
            PcAt386Machine machine = new PcAt386Machine();
            PcAt286Machine old = new PcAt286Machine();
            try
            {
                Assert.That(machine.CardDetails(machine.CurrentCardSetup(), 5), Does.StartWith("Video BIOS: the machine's vgabios ROM").And.Contain("at C0000h-"));
                Assert.That(old.CardDetails(old.CurrentCardSetup(), 5), Does.StartWith("No video BIOS"));
            }
            finally
            {
                machine.Dispose();
                old.Dispose();
            }
        }

        // The card in slot 5 after a whole card list, with a version argument first or none.
        private static IIsaCard? CardInSlot5After(string? version, string[] list)
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                List<string> args = new List<string>();
                if (version != null)
                {
                    args.Add(version);
                }
                for (int i = 0; i < list.Length; i++)
                {
                    args.Add(list[i]);
                }
                machine.ConfigureFromArgs(args.ToArray());
                return machine.Isa.CardIn(5);
            }
            finally
            {
                machine.Dispose();
            }
        }

        // The video BIOS the machine resolved (its vgabios ROM slot), or an empty array.
        private static byte[] VideoBiosOf(PcAtMachineBase machine)
        {
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].Slot == "vgabios" && report[i].IsSatisfied)
                {
                    return report[i].Data;
                }
            }
            return Array.Empty<byte>();
        }

        // Pixels of a frame that are not black.
        private static int LitPixels(IDisplayChip screen)
        {
            uint[]? frame = screen.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null);
            int lit = 0;
            for (int i = 0; i < frame!.Length; i++)
            {
                if ((frame[i] & 0x00FFFFFFu) != 0)
                {
                    lit++;
                }
            }
            return lit;
        }
    }
}
