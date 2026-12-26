//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.ATA;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The PC/AT's hard disk and floppy controllers as ISA cards (ISA design phase 3, 2026-11-17):
    /// the IBM AT Fixed Disk and Diskette Drive Adapter (card <c>atdisk</c>) and the second IDE
    /// channel (card <c>ide2</c>), in the default card set at the ports, interrupts and DMA channel
    /// the board had, and given back to a card list written before they were cards.
    /// </summary>
    /// <remarks>
    /// Addresses from the IBM PC AT Technical Reference, March 1984, the adapter's chapter,
    /// Interfaces: primary 1F0h-1F7h and 3F6h (fixed disk, IRQ 14), 3F0h (diskette, IRQ 6, DMA 2);
    /// secondary 170h-177h and 376h, and 370h.
    /// </remarks>
    [TestFixture]
    public class PcAtDiskAdapterCardTests
    {
        private const byte StatusBsy = 0x80;
        private const byte StatusDrq = 0x08;
        private const byte CmdIdentify = 0xEC;

        /// <summary>
        /// A new machine has the adapter in slot 6 and the second channel in slot 8, with no clash
        /// among its cards, and the ports where the board had them: 3F6h reaches the IDE channel,
        /// not the floppy controller.
        /// </summary>
        [Test]
        public void NewMachine_HasBothCards_AtTheBoardsPorts()
        {
            PcAt286Machine machine = new PcAt286Machine();
            try
            {
                Assert.That(machine.Isa.CardIn(6), Is.InstanceOf<AtFixedDiskDisketteCard>());
                Assert.That(machine.Isa.CardIn(8), Is.InstanceOf<SecondIdeChannelCard>());
                Assert.That(machine.Isa.FindClashes(), Is.Empty);
                Assert.That(DeviceAt(machine, 0x1F0), Is.InstanceOf<AtIdeAdapter>());
                Assert.That(DeviceAt(machine, 0x3F6), Is.InstanceOf<AtIdeControlPort>());
                Assert.That(DeviceAt(machine, 0x3F2), Is.InstanceOf<AtDiskettePorts>());
                Assert.That(DeviceAt(machine, 0x3F7), Is.InstanceOf<AtDisketteControlPort>());
                Assert.That(DeviceAt(machine, 0x170), Is.InstanceOf<AtIdeAdapter>());
                Assert.That(DeviceAt(machine, 0x376), Is.InstanceOf<AtIdeControlPort>());
                Assert.That(DeviceAt(machine, 0x3F0)!.Name, Is.EqualTo("NEC uPD765A FDC"), "the name the board's controller had");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A drive's interrupt reaches IRQ 14 (slave 8259 input 6) through the card's slot, as it
        /// did from the board.
        /// </summary>
        [Test]
        public void DriveInterrupt_ReachesIrq14_ThroughTheSlot()
        {
            PcAt286Machine machine = new PcAt286Machine();
            try
            {
                Assert.That(machine.CreateHardDiskImage(0, 10), Is.Not.Null);
                ISystemBus bus = machine.Bus;
                InitPics(bus);

                bus.WriteIO(0x1F6, 0xA0);
                bus.WriteIO(0x1F7, CmdIdentify);
                machine.IdeChannel.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
                bus.WriteIO(0xA0, 0x0A); // OCW3: read the IRR

                Assert.That(bus.ReadIO(0xA0) & 0x40, Is.EqualTo(0x40), "slave input 6 (IRQ 14) requested");
                Assert.That(machine.Isa.SlotOf(machine.Isa.CardIn(6)!), Is.EqualTo(6));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// Taking the adapter out (<c>--isa6=empty</c>) takes the hard disk and floppy ports off
        /// the bus (they float to FFh) and frees DMA channel 2; putting it back brings them back.
        /// While it is in, channel 2 is the floppy controller's.
        /// </summary>
        [Test]
        public void AdapterOut_TakesThePortsAway_AndFreesDma2()
        {
            PcAt486Machine machine = new PcAt486Machine();
            try
            {
                Assert.Throws<InvalidOperationException>(() => machine.DetachDmaPeripheral(2), "the floppy controller has channel 2");
                byte statusBefore = machine.Bus.ReadIO(0x3F4);

                machine.ConfigureFromArgs(new[] { "--isa6=empty" });
                Assert.That(machine.Isa.CardIn(6), Is.Null, "taken out as asked");
                Assert.That(machine.Bus.ReadIO(0x3F4), Is.EqualTo((byte)0xFF), "no floppy controller");
                Assert.That(machine.Bus.ReadIO(0x3F6), Is.EqualTo((byte)0xFF), "no fixed disk register");
                Assert.That(DeviceAt(machine, 0x1F0), Is.Null, "no task file");
                Assert.DoesNotThrow(() => machine.DetachDmaPeripheral(2), "channel 2 is free");

                machine.ConfigureFromArgs(new[] { "--isa6=atdisk" });
                Assert.That(machine.Bus.ReadIO(0x3F4), Is.EqualTo(statusBefore));
                Assert.That(DeviceAt(machine, 0x1F0), Is.InstanceOf<AtIdeAdapter>());
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The secondary jumpers move the task file to 170h and the diskette ports to 370h, with
        /// the second IDE channel card taken out (it uses 170h too).
        /// </summary>
        [Test]
        public void SecondaryJumpers_MoveThePorts()
        {
            PcAt286Machine machine = new PcAt286Machine();
            try
            {
                byte status = machine.Bus.ReadIO(0x3F4);
                machine.ConfigureFromArgs(new[] { "--isa8=empty", "--isa6=atdisk,disk=170,diskette=370" });

                Assert.That(machine.CardSetupProblems(), Is.Empty);
                Assert.That(machine.Bus.ReadIO(0x374), Is.EqualTo(status), "the main status register at 374h");
                Assert.That(machine.Bus.ReadIO(0x3F4), Is.EqualTo((byte)0xFF));
                Assert.That(DeviceAt(machine, 0x170), Is.InstanceOf<AtIdeAdapter>());
                Assert.That(DeviceAt(machine, 0x376), Is.InstanceOf<AtIdeControlPort>());
                Assert.That(DeviceAt(machine, 0x377), Is.InstanceOf<AtDisketteControlPort>());
                Assert.That(DeviceAt(machine, 0x1F0), Is.Null);
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A whole card list written before the controllers were cards (every slot named, none of
        /// them a disk card) gets both cards back in their default slots.
        /// </summary>
        [Test]
        public void OlderWholeList_GetsBothCardsBack()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(new[]
                {
                    "--isa1=serial", "--isa2=ne2000,irq=2", "--isa3=parallel", "--isa4=empty", "--isa5=empty",
                    "--isa6=empty", "--isa7=serial,port=COM2", "--isa8=empty",
                });

                Assert.That(machine.Isa.CardIn(6), Is.InstanceOf<AtFixedDiskDisketteCard>());
                Assert.That(machine.Isa.CardIn(8), Is.InstanceOf<SecondIdeChannelCard>());
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// An older whole list that uses slots 6 and 8 for other cards: the disk cards go in the
        /// first free 16-bit slots, 4 and 5.
        /// </summary>
        [Test]
        public void OlderWholeList_WithTheirSlotsTaken_PutsThemInFreeSlots()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(new[]
                {
                    "--isa1=serial", "--isa2=ne2000,irq=2", "--isa3=parallel", "--isa4=empty", "--isa5=empty",
                    "--isa6=serial,port=COM3", "--isa7=serial,port=COM2", "--isa8=serial,port=COM4",
                });

                // Since 2026-11-18 the video card was on the board too and goes back first, in
                // its default slot 5; the adapter takes slot 4, and no slot is left for the
                // second IDE channel, which the problems say.
                Assert.That(machine.Isa.CardIn(4), Is.InstanceOf<AtFixedDiskDisketteCard>());
                Assert.That(machine.Isa.CardIn(5), Is.InstanceOf<VgaDisplayAdapterCard>());
                Assert.That(machine.CardSetupProblems(), Has.Count.EqualTo(1));
                Assert.That(machine.CardSetupProblems()[0], Does.StartWith("The IDE adapter, second channel was part of the board").And.Contain("no slot is free"));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A whole list that names one of the disk cards is a list from after they became cards,
        /// so the one it leaves out stays out.
        /// </summary>
        [Test]
        public void NewerWholeList_WithoutTheAdapter_KeepsItOut()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(new[]
                {
                    "--isa1=serial", "--isa2=ne2000,irq=2", "--isa3=parallel", "--isa4=empty", "--isa5=empty",
                    "--isa6=empty", "--isa7=serial,port=COM2", "--isa8=ide2",
                });

                Assert.That(machine.Isa.CardIn(6), Is.Null);
                Assert.That(machine.Isa.CardIn(8), Is.InstanceOf<SecondIdeChannelCard>());
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A card list saved before the controllers were cards (the IsaSlots section of a
        /// machine's settings, which lists the fitted slots only) reads back with both cards.
        /// </summary>
        [Test]
        public void OlderSavedList_ReadsBackWithBothCards()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                List<IsaSlotEntry> saved = new List<IsaSlotEntry>
                {
                    new IsaSlotEntry { Slot = 1, Card = "serial" },
                    new IsaSlotEntry { Slot = 7, Card = "serial", Jumpers = new Dictionary<string, string> { { "port", "COM2" } } },
                };
                List<string> problems = new List<string>();

                IsaCardSetup setup = IsaCardSetup.FromEntries(machine, saved, problems);

                Assert.That(problems, Is.Empty);
                Assert.That(setup.CardIn(6), Is.EqualTo("atdisk"));
                Assert.That(setup.CardIn(8), Is.EqualTo("ide2"));
                Assert.That(setup.IsEmpty(2), Is.True, "the rest of the list is as saved");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A second adapter is refused with a problem in plain words: the machine has one floppy
        /// controller and one first IDE channel.
        /// </summary>
        [Test]
        public void SecondAdapter_IsLeftOut_WithAProblem()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa4=atdisk,disk=170,diskette=370", "--isa8=empty" });

                Assert.That(machine.Isa.CardIn(4), Is.Null);
                Assert.That(machine.Isa.CardIn(6), Is.InstanceOf<AtFixedDiskDisketteCard>());
                Assert.That(string.Join(" ", machine.CardSetupProblems()), Does.Contain("a second disk adapter is not emulated"));
            }
            finally
            {
                machine.Dispose();
            }
        }

        // The device the bus hands a port to (the first in its list that maps it), or null.
        private static IIODevice? DeviceAt(PcAtMachineBase machine, uint port)
        {
            IReadOnlyList<IIODevice> devices = machine.Bus.GetIODevices();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i].IsMappedPort(port))
                {
                    return devices[i];
                }
            }
            return null;
        }

        // The two 8259s set up the way the AT BIOS does (ICW1 11h, vectors 08h and 70h, the
        // cascade on IRQ 2, 8086 mode), all lines unmasked.
        private static void InitPics(ISystemBus bus)
        {
            bus.WriteIO(0x20, 0x11);
            bus.WriteIO(0x21, 0x08);
            bus.WriteIO(0x21, 0x04);
            bus.WriteIO(0x21, 0x01);
            bus.WriteIO(0x21, 0x00);
            bus.WriteIO(0xA0, 0x11);
            bus.WriteIO(0xA1, 0x70);
            bus.WriteIO(0xA1, 0x02);
            bus.WriteIO(0xA1, 0x01);
            bus.WriteIO(0xA1, 0x00);
        }
    }
}
