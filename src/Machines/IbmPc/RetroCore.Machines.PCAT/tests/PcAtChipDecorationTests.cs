//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.ATA;
using RetroCore.Chips.Intel.Keyboard.I8042;
using RetroCore.Devices.ATA;
using NUnit.Framework;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Locks the chip browser metadata of the PC/AT chips: every chip on the PC/AT I/O bus
    /// carries <c>[Chip]</c> and a register map, and the peek reads of the IDE adapter, the
    /// IDE control port and the CS4031 chipset change nothing.
    /// </summary>
    [TestFixture]
    [Category("ChipDecoration")]
    public class PcAtChipDecorationTests
    {
        private const uint Base = 0x1F0;
        private const uint StatusPort = 0x1F7;
        private const uint ControlPort = 0x3F6;
        private const byte CmdIdentify = 0xEC;

        /// <summary>
        /// Every device on the I/O bus of each PC/AT model that is not bus plumbing names itself
        /// with <c>[Chip]</c> and declares a flat or an indirect register map.
        /// </summary>
        [Test]
        public void Every_chip_on_the_io_bus_is_decorated()
        {
            PcAtMachineBase[] machines = new PcAtMachineBase[]
            {
                new PcAt286Machine(),
                new PcAt386Machine(),
                new PcAt486Machine(),
                new PcAt486Cs4031Machine(),
            };
            List<string> missing = new List<string>();
            for (int m = 0; m < machines.Length; m++)
            {
                IReadOnlyList<IIODevice> devices = machines[m].Bus.GetIODevices();
                Assert.That(devices.Count, Is.GreaterThan(0), machines[m].GetType().Name + " lists its I/O devices");
                for (int i = 0; i < devices.Count; i++)
                {
                    Type t = devices[i].GetType();
                    if (ChipRegisterInspection.IsInfrastructure(t))
                    {
                        continue;
                    }
                    if (Attribute.GetCustomAttribute(t, typeof(ChipAttribute)) == null)
                    {
                        missing.Add(machines[m].GetType().Name + ": " + t.Name + " has no [Chip]");
                    }
                    if (!ChipRegisterInspection.HasRegisterMap(devices[i]))
                    {
                        missing.Add(machines[m].GetType().Name + ": " + t.Name + " has no register map");
                    }
                }
                machines[m].Dispose();
            }
            Assert.That(missing, Is.Empty, string.Join("; ", missing));
        }

        /// <summary>
        /// The IDE control block at 0x3F6 is a chip of its own, so the chip browser shows it.
        /// </summary>
        [Test]
        public void Ide_control_block_is_a_decorated_chip_on_the_bus()
        {
            PcAt286Machine machine = new PcAt286Machine();
            IReadOnlyList<IIODevice> devices = machine.Bus.GetIODevices();
            int found = 0;
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is AtIdeControlPort control)
                {
                    found++;
                    Assert.That(control.StartPort == 0x3F6 || control.StartPort == 0x376, Is.True);
                }
            }
            machine.Dispose();
            Assert.That(found, Is.EqualTo(2), "one control port per IDE channel");
        }

        /// <summary>
        /// The adapter's register map is the ATA command block at offsets 0-7, with the Data and
        /// Status reads marked as changing the channel.
        /// </summary>
        [Test]
        public void Ide_adapter_register_map_is_the_ata_command_block()
        {
            ChipRegisterMapAttribute? map = (ChipRegisterMapAttribute?)Attribute.GetCustomAttribute(
                typeof(AtIdeAdapter), typeof(ChipRegisterMapAttribute));
            Assert.That(map, Is.Not.Null);
            Assert.That(map!.RegisterEnum, Is.EqualTo(typeof(AtIdeRegister)));

            AtIdeAdapter adapter = new AtIdeAdapter(new AtaBus(), Base, "test");
            ChipRegisterDescriptor[] regs = ChipRegisterInspection.DescribeRegisters(adapter);
            Assert.That(regs.Length, Is.EqualTo(8));
            for (int i = 0; i < regs.Length; i++)
            {
                Assert.That(regs[i].Offset, Is.EqualTo((ulong)i), regs[i].Name);
                Assert.That(regs[i].Description, Is.Not.Empty, regs[i].Name);
            }
            Assert.That(regs[0].Access, Is.EqualTo(RegisterAccess.ReadHasSideEffects), "Data");
            Assert.That(regs[7].Access, Is.EqualTo(RegisterAccess.ReadHasSideEffects), "Status");
            Assert.That(regs[7].BitsEnum, Is.EqualTo(typeof(AtaStatus)));
            Assert.That(regs[6].BitsEnum, Is.EqualTo(typeof(AtaDeviceHeadBits)));
        }

        /// <summary>
        /// A peek of Status leaves the drive's interrupt pending and is not reported as a bus
        /// read; a real read of Status clears it (ATA/ATAPI-4).
        /// </summary>
        [Test]
        public void Ide_status_peek_does_not_clear_the_interrupt()
        {
            AtaBus channel = NewChannelWithDisk(out AtIdeAdapter adapter);
            Identify(adapter, channel);
            Assert.That(channel.Interrupt, Is.True, "IDENTIFY raises the interrupt");

            int activity = 0;
            channel.OnBusActivity += (AtaRegister register, ushort value, bool isWrite) => activity++;

            byte peeked = adapter.PeekPort(StatusPort);
            Assert.That(channel.Interrupt, Is.True, "peek must not clear the interrupt");
            Assert.That(adapter.PeekPort(StatusPort), Is.EqualTo(peeked));
            Assert.That(activity, Is.EqualTo(0), "a peek is not reported as a bus read");

            byte read = adapter.ReadPort(StatusPort);
            Assert.That(read, Is.EqualTo(peeked), "peek and read give the same byte");
            Assert.That(channel.Interrupt, Is.False, "a live Status read clears the interrupt");
            Assert.That(activity, Is.EqualTo(1));
        }

        /// <summary>
        /// A peek of the data port shows the next word's low byte without taking it, and a peek
        /// of 0x1F1 between the two halves of a word shows the latched high byte without
        /// releasing it.
        /// </summary>
        [Test]
        public void Ide_data_peek_does_not_move_the_transfer()
        {
            AtaBus channel = NewChannelWithDisk(out AtIdeAdapter adapter);
            Identify(adapter, channel);

            byte lowPeek = adapter.PeekPort(Base);
            Assert.That(adapter.PeekPort(Base), Is.EqualTo(lowPeek), "a peek does not take the word");
            byte low = adapter.ReadPort(Base);
            Assert.That(low, Is.EqualTo(lowPeek));

            byte highPeek = adapter.PeekPort(Base + 1);
            Assert.That(adapter.PeekPort(Base + 1), Is.EqualTo(highPeek), "a peek does not release the latched high byte");
            byte high = adapter.ReadPort(Base + 1);
            Assert.That(high, Is.EqualTo(highPeek), "the peek showed the latched high byte, not the Error register");
        }

        /// <summary>
        /// The control port reads Alternate Status, which leaves the interrupt pending.
        /// </summary>
        [Test]
        public void Ide_control_port_reads_alternate_status()
        {
            AtaBus channel = NewChannelWithDisk(out AtIdeAdapter adapter);
            AtIdeControlPort control = new AtIdeControlPort(channel, ControlPort, "test control");
            Identify(adapter, channel);

            byte alt = control.ReadPort(ControlPort);
            Assert.That(alt, Is.EqualTo(adapter.PeekPort(StatusPort)));
            Assert.That(channel.Interrupt, Is.True, "Alternate Status does not clear the interrupt");
            Assert.That(ChipRegisterInspection.DescribeRegisters(control).Length, Is.EqualTo(1));
        }

        /// <summary>
        /// A look at Alternate Status is not reported as a read of the guest; a real read is.
        /// </summary>
        [Test]
        public void Ide_control_port_peek_is_not_reported_as_a_bus_read()
        {
            AtaBus channel = NewChannelWithDisk(out AtIdeAdapter adapter);
            AtIdeControlPort control = new AtIdeControlPort(channel, ControlPort, "test control");
            Identify(adapter, channel);
            int activity = 0;
            channel.OnBusActivity += (AtaRegister register, ushort value, bool isWrite) => activity++;

            byte peeked = control.PeekPort(ControlPort);
            Assert.That(activity, Is.Zero);
            Assert.That(control.ReadPort(ControlPort), Is.EqualTo(peeked));
            Assert.That(activity, Is.EqualTo(1));
        }

        /// <summary>
        /// The ports of the system board that are no chip of their own on the drawing, the DMA page registers and ports
        /// 61h and 92h, are listed with their registers.
        /// </summary>
        [Test]
        public void System_board_ports_are_chips_with_registers()
        {
            using PcAt286Machine machine = new PcAt286Machine();
            machine.Bus.WriteIO(0x81, 0x12);
            int found = 0;
            IReadOnlyList<IIODevice> devices = machine.Bus.GetIODevices();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is PcAtDmaPagePorts pages)
                {
                    found++;
                    Assert.That(ChipRegisterInspection.TryResolveRegister(pages, "Channel2", out ChipRegisterDescriptor? channel2), Is.True);
                    Assert.That(ChipRegisterInspection.ReadRegister(pages, channel2!, 0, live: false), Is.EqualTo(0x12));
                }
                if (devices[i] is PcAtSystemPortA || devices[i] is PcAtSystemPortB)
                {
                    found++;
                    Assert.That(ChipRegisterInspection.DescribeRegisters(devices[i]).Length, Is.EqualTo(1), devices[i].Name);
                }
            }
            Assert.That(found, Is.EqualTo(3));
        }

        /// <summary>
        /// The CS4031's registers are an indirect map read without the index port, and a peek of
        /// port 23h does not use up the index the way a real read does (p.28).
        /// </summary>
        [Test]
        public void Cs4031_peek_keeps_the_index_and_registers_are_indirect()
        {
            Assert.That(Attribute.GetCustomAttribute(typeof(Cs4031Chipset), typeof(ChipRegisterMapAttribute)), Is.Null,
                "a flat map would read DRAM, the chip also decodes memory");
            Assert.That(Attribute.GetCustomAttribute(typeof(Cs4031Chipset), typeof(ChipIndirectRegisterMapAttribute)), Is.Not.Null);

            Cs4031Chipset chip = new Cs4031Chipset(new Cs4031DramDepth[] { Cs4031DramDepth.Deep1M });
            chip.WritePort(0x22, 0x14);
            chip.WritePort(0x23, 0x05);

            Assert.That(chip.PeekIndirectRegister(0, 0x14), Is.EqualTo((byte)0x05));
            Assert.That(chip.PeekIndirectRegister(0, 0x02), Is.EqualTo((byte)0xFF), "an index no chip owns");

            chip.WritePort(0x22, 0x14);
            Assert.That(chip.PeekPort(0x23), Is.EqualTo((byte)0x05));
            Assert.That(chip.PeekPort(0x23), Is.EqualTo((byte)0x05), "a peek does not use up the index");
            Assert.That(chip.ReadPort(0x23), Is.EqualTo((byte)0x05));
            Assert.That(chip.ReadPort(0x23), Is.EqualTo((byte)0xFF), "the real read did use it up");
        }

        /// <summary>
        /// The CS4031's 8042 port decode shows the 8042's own register map.
        /// </summary>
        [Test]
        public void Cs4031_keyboard_decode_uses_the_8042_map()
        {
            ChipRegisterMapAttribute? map = (ChipRegisterMapAttribute?)Attribute.GetCustomAttribute(
                typeof(Cs4031KeyboardPorts), typeof(ChipRegisterMapAttribute));
            Assert.That(map, Is.Not.Null);
            Assert.That(map!.RegisterEnum, Is.EqualTo(typeof(I8042Register)));
            Assert.That(Attribute.GetCustomAttribute(typeof(Cs4031KeyboardPorts), typeof(ChipAttribute)), Is.Not.Null);
        }

        private static AtaBus NewChannelWithDisk(out AtIdeAdapter adapter)
        {
            AtaBus channel = new AtaBus();
            AtaDiskConfig config = new AtaDiskConfig(1024, 16, 4, 16, model: "TEST DISK");
            channel.AttachDevice(new AtaHardDisk(config, deviceId: 0), 0);
            channel.Reset();
            adapter = new AtIdeAdapter(channel, Base, "test");
            return channel;
        }

        private static void Identify(AtIdeAdapter adapter, AtaBus channel)
        {
            adapter.WritePort(Base + 6, 0xA0);         // select device 0
            adapter.WritePort(StatusPort, CmdIdentify);
            channel.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
        }
    }
}
