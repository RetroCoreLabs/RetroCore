//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
    /// The display attached to the real channel subsystem: an operator Enter becomes a queued
    /// I/O interruption with Attention in the CSW (GA23-0061-2 Figure 3-6; GA22-7000-4 page 229).
    /// </summary>
    [TestFixture]
    public sealed class ChannelAttentionTests
    {
        [Test]
        public void Enter_at_the_station_queues_an_attention_interruption()
        {
            const uint storage = 64 * 1024;
            byte[] mem = new byte[storage];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, storage - 1, mem, "main storage").Build();
            S370Cpu cpu = new S370Cpu(bus, S370Model.System370, storage);
            S370ChannelSubsystem channels = new S370ChannelSubsystem(bus, cpu);
            channels.InstallChannel(0);
            Ibm3270Display device = new Ibm3270Display(new Ibm3270Settings { Port = 0 });
            channels.Attach(0x0C0, device);
            FakeStation station = new FakeStation(device);

            long now = 0;
            device.StationConnected(station);
            Tick(device, channels, ref now);
            Assert.That(channels.TryTakeInterruption(0xFFFFFFFF, out _, out ulong on), Is.True);
            Assert.That((byte)(on >> 24), Is.EqualTo((byte)S370UnitStatus.DeviceEnd), "switched on");
            Assert.That(device.Select(Ibm3274Command.EraseWrite), Is.EqualTo(S370UnitStatus.None));
            S370UnitStatus ending = device.Execute(Ibm3274Command.EraseWrite, new FakeDataPath(new byte[] { 0xC3, Order3270.StartField, 0x40, Order3270.InsertCursor }), out _);
            Assert.That(ending, Is.EqualTo(S370UnitStatus.ChannelEnd));

            // The channel takes the Channel End (as it would at the end of the data transfer).
            device.StatusTaken(ending, false);
            Tick(device, channels, ref now);

            // The Erase/Write ended with Channel End alone; its Device End comes after the buffer
            // transfer as asynchronous status (GA23-0061-2 page 3-7), here an interruption because
            // the write was not started through the channel.
            Assert.That(channels.TryTakeInterruption(0xFFFFFFFF, out _, out ulong writeEnd), Is.True);
            Assert.That((byte)(writeEnd >> 24), Is.EqualTo((byte)S370UnitStatus.DeviceEnd));
            Tick(device, channels, ref now);
            Assert.That(channels.TryTakeInterruption(0xFFFFFFFF, out _, out _), Is.False);

            Assert.That(station.Terminal.Type('A'), Is.True);
            Assert.That(station.Press(Aid.Enter), Is.True);
            for (int i = 0; i < 4; i++)
            {
                Tick(device, channels, ref now);
            }

            Assert.That(channels.TryTakeInterruption(0xFFFFFFFF, out ushort address, out ulong csw), Is.True);
            Assert.That(address, Is.EqualTo(0x0C0));
            Assert.That((byte)(csw >> 24), Is.EqualTo((byte)S370UnitStatus.Attention), "unit status, CSW bits 32-39");
        }

        private static void Tick(Ibm3270Display device, S370ChannelSubsystem channels, ref long now)
        {
            now += 1000;
            SchedulerTick tick = new SchedulerTick(now, 0);
            device.Clock(tick);
            channels.Clock(tick);
        }
    }
}
