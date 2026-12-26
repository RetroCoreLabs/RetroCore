//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using RetroIO.Protocols.Tn3270;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.Display3270.Tests
{
    /// <summary>
    /// The display's write endings through the real <see cref="S370ChannelSubsystem"/>: Channel End
    /// alone, then Device End (GA23-0061-2 page 3-7), and the unit check on the Device End of a
    /// Write Structured Field or a write with Start Print that has a command chained after it
    /// (Figure 3-6 part 2, page 3-10).
    /// </summary>
    [TestFixture]
    public sealed class ChannelChainingTests
    {
        private const ushort Address = 0x0C0;
        private const uint StorageSize = 64 * 1024;
        private const byte ChannelEnd = 0x08;
        private const byte DeviceEnd = 0x04;
        private const byte UnitCheck = 0x02;
        private const byte Attention = 0x80;

        // CCW flags: command chaining, suppress length indication.
        private const byte ChainCommand = 0x40;
        private const byte Sli = 0x20;

        private byte[] _memory = null!;
        private S370ChannelSubsystem _channels = null!;
        private Ibm3270Display _device = null!;
        private long _now;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _memory = new byte[StorageSize];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, StorageSize - 1, _memory, "main storage").Build();
            S370Cpu cpu = new S370Cpu(bus, S370Model.System370, StorageSize);
            _channels = new S370ChannelSubsystem(bus, cpu);
            _channels.InstallChannel(0);
            _device = new Ibm3270Display(new Ibm3270Settings { Port = 0 });
            _channels.Attach(Address, _device);

            // A client: the display is switched on, and its Device End is taken.
            _device.StationConnected(new FakeStation(_device));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd));
        }

        [Test]
        public void An_unchained_erase_write_interrupts_with_channel_end_and_then_device_end()
        {
            Put(0x200, 0xC3, Order3270.StartField, 0x40, Order3270.InsertCursor);
            Ccw(0x100, Ibm3274Command.EraseWrite, 0x200, Sli, 4);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd));
        }

        [Test]
        public void A_write_chained_to_no_operation_ends_the_chain_normally()
        {
            // No Start Print: chaining after a write is allowed; the channel waits for the
            // write's Device End, then runs the No Operation (CE, DE at selection).
            Put(0x200, 0xC3, 0xC1);
            Ccw(0x100, Ibm3274Command.Write, 0x200, ChainCommand | Sli, 2);
            Ccw(0x108, Ibm3274Command.NoOperation, 0x200, Sli, 1);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(_device.SenseByte, Is.EqualTo(0));
        }

        [Test]
        public void A_write_structured_field_chained_to_another_command_ends_device_end_unit_check()
        {
            // Figure 3-6 part 2: "a WSF command was chained to a subsequent command": DE, UC on
            // the WSF's own Device End, sense OC; the chained No Operation never runs.
            // Set Reply Mode, partition 0, field mode (GA23-0059-4 page 5-61).
            Put(0x200, 0x00, 0x05, 0x09, 0x00, 0x00);
            Ccw(0x100, Ibm3274Command.WriteStructuredField, 0x200, ChainCommand | Sli, 5);
            Ccw(0x108, Ibm3274Command.NoOperation, 0x200, Sli, 1);
            Assert.That(StartIo(), Is.EqualTo(0));
            ulong csw = WaitInterruption();
            Assert.That(Status(csw), Is.EqualTo(DeviceEnd | UnitCheck));
            Assert.That(_device.SenseByte, Is.EqualTo(Ibm3274Sense.OperationCheck));
            Assert.That(CommandAddress(csw), Is.EqualTo(0x108u), "the CSW points after the WSF, not after the No Operation");
        }

        [Test]
        public void A_query_chained_to_another_command_still_raises_attention_after_the_unit_check()
        {
            Put(0x200, 0x00, 0x05, 0x01, 0xFF, 0x02);
            Ccw(0x100, Ibm3274Command.WriteStructuredField, 0x200, ChainCommand | Sli, 5);
            Ccw(0x108, Ibm3274Command.NoOperation, 0x200, Sli, 1);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd | UnitCheck));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(Attention), "page 1-35");
        }

        [Test]
        public void A_write_with_start_print_chained_to_another_command_ends_device_end_unit_check()
        {
            // Figure 3-6 part 2, display column: a Write "containing a WCC with a Start Print bit
            // is chained to a subsequent command".
            Put(0x200, 0x08, 0xC1);
            Ccw(0x100, Ibm3274Command.Write, 0x200, ChainCommand | Sli, 2);
            Ccw(0x108, Ibm3274Command.NoOperation, 0x200, Sli, 1);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd | UnitCheck));
            Assert.That(_device.SenseByte, Is.EqualTo(Ibm3274Sense.OperationCheck));
        }

        [Test]
        public void A_write_structured_field_that_ends_its_program_is_not_a_chaining_error()
        {
            Put(0x200, 0x00, 0x05, 0x09, 0x00, 0x00);
            Ccw(0x100, Ibm3274Command.WriteStructuredField, 0x200, Sli, 5);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd));
            Assert.That(_device.SenseByte, Is.EqualTo(0));
        }

        private static byte Status(ulong csw) => (byte)(csw >> 24);

        // CSW bits 8-31: the command address.
        private static uint CommandAddress(ulong csw) => (uint)(csw >> 32) & 0xFFFFFF;

        private void Put(uint at, params byte[] data) => Array.Copy(data, 0, _memory, at, data.Length);

        private void Ccw(uint at, byte command, uint data, byte flags, ushort count)
        {
            Put32(at, ((uint)command << 24) | data);
            Put32(at + 4, ((uint)flags << 24) | count);
        }

        private void Put32(uint a, uint v)
        {
            _memory[a] = (byte)(v >> 24);
            _memory[a + 1] = (byte)(v >> 16);
            _memory[a + 2] = (byte)(v >> 8);
            _memory[a + 3] = (byte)v;
        }

        private int StartIo()
        {
            Put32(72, 0x100);
            return _channels.StartIo(Address, false);
        }

        private ulong WaitInterruption()
        {
            for (int i = 0; i < 10_000; i++)
            {
                if (_channels.TryTakeInterruption(0xFFFFFFFFu, out ushort addr, out ulong csw))
                {
                    Assert.That(addr, Is.EqualTo(Address));
                    return csw;
                }

                _now += 10_000;
                SchedulerTick tick = new SchedulerTick(_now, 0);
                _device.Clock(tick);
                _channels.Clock(tick);
            }

            throw new TimeoutException("no interruption from the display");
        }
    }
}
