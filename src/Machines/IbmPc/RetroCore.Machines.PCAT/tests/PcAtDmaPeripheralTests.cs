//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.Intel.DMA;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// A device on an 8-bit DMA channel other than the floppy's: the PC/AT routes each
    /// transfer's byte and the end of the count to the device on that channel.
    /// </summary>
    /// <remarks>
    /// The 8237 is programmed through its ports the way DOS software does (8237A data sheet:
    /// the flip-flop clear at 0Ch, address and count of channel 1 at 02h and 03h, the mode
    /// register at 0Bh, the single mask bit at 0Ah), with channel 1's page register at 83h.
    /// </remarks>
    [TestFixture]
    public class PcAtDmaPeripheralTests
    {
        [Test]
        public void MemoryToDevice_OnChannel1_DeliversEachByteAndTheEndOfTheCount()
        {
            PcAt486Machine machine = new PcAt486Machine();
            RecordingDevice device = new RecordingDevice(machine, 1);
            machine.AttachDmaPeripheral(1, device);
            // Four bytes at physical 0x12340.
            machine.Bus.WriteMemory(0x12340, 0x11);
            machine.Bus.WriteMemory(0x12341, 0x22);
            machine.Bus.WriteMemory(0x12342, 0x33);
            machine.Bus.WriteMemory(0x12343, 0x44);
            ProgramChannel1(machine, mode: 0x49, address: 0x2340, page: 0x01, count: 3);   // single, increment, read (memory to device)

            for (int i = 0; i < 4; i++)
            {
                device.Request();
                RunDma(machine);
            }

            Assert.That(device.Received, Is.EqualTo(new byte[] { 0x11, 0x22, 0x33, 0x44 }));
            Assert.That(device.TerminalCounts, Is.EqualTo(1), "EOP once, with the fourth byte");
        }

        [Test]
        public void DeviceToMemory_OnChannel1_WritesTheDevicesBytes()
        {
            PcAt486Machine machine = new PcAt486Machine();
            RecordingDevice device = new RecordingDevice(machine, 1);
            device.ToSend.Enqueue(0xA5);
            device.ToSend.Enqueue(0x5A);
            machine.AttachDmaPeripheral(1, device);
            ProgramChannel1(machine, mode: 0x45, address: 0x0500, page: 0x02, count: 1);   // single, increment, write (device to memory)

            for (int i = 0; i < 2; i++)
            {
                device.Request();
                RunDma(machine);
            }

            Assert.That(machine.Bus.ReadMemory(0x20500), Is.EqualTo((byte)0xA5));
            Assert.That(machine.Bus.ReadMemory(0x20501), Is.EqualTo((byte)0x5A));
            Assert.That(device.TerminalCounts, Is.EqualTo(1));
        }

        [Test]
        public void AChannelWithoutADevice_ReadsFFh()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.Bus.WriteMemory(0x30000, 0x00);
            ProgramChannel1(machine, mode: 0x45, address: 0x0000, page: 0x03, count: 0);

            machine.SetDmaRequest(1, true);
            RunDma(machine);
            machine.SetDmaRequest(1, false);

            Assert.That(machine.Bus.ReadMemory(0x30000), Is.EqualTo((byte)0xFF), "nothing drives the data bus");
        }

        [Test]
        public void TheFloppyKeepsChannel2_And16BitChannelsAreRefused()
        {
            PcAt486Machine machine = new PcAt486Machine();
            RecordingDevice device = new RecordingDevice(machine, 2);

            Assert.Throws<InvalidOperationException>(() => machine.AttachDmaPeripheral(2, device));
            Assert.Throws<InvalidOperationException>(() => machine.DetachDmaPeripheral(2));
            Assert.Throws<ArgumentOutOfRangeException>(() => machine.AttachDmaPeripheral(5, device));
        }

        [Test]
        public void DetachedDevice_GetsNoMoreBytes()
        {
            PcAt486Machine machine = new PcAt486Machine();
            RecordingDevice device = new RecordingDevice(machine, 1);
            machine.AttachDmaPeripheral(1, device);
            machine.Bus.WriteMemory(0x12340, 0x77);
            ProgramChannel1(machine, mode: 0x49, address: 0x2340, page: 0x01, count: 3);

            machine.DetachDmaPeripheral(1);
            machine.SetDmaRequest(1, true);
            RunDma(machine);
            machine.SetDmaRequest(1, false);

            Assert.That(device.Received, Is.Empty);
        }

        private static void ProgramChannel1(PcAt486Machine machine, byte mode, ushort address, byte page, ushort count)
        {
            machine.Bus.WriteIO(0x0A, 0x05);                   // mask channel 1
            machine.Bus.WriteIO(0x0C, 0x00);                   // clear the byte flip-flop
            machine.Bus.WriteIO(0x0B, mode);
            machine.Bus.WriteIO(0x02, (byte)address);
            machine.Bus.WriteIO(0x02, (byte)(address >> 8));
            machine.Bus.WriteIO(0x83, page);
            machine.Bus.WriteIO(0x03, (byte)count);
            machine.Bus.WriteIO(0x03, (byte)(count >> 8));
            machine.Bus.WriteIO(0x0A, 0x01);                   // unmask channel 1
        }

        // A few microseconds of machine time: the 8237s are clocked by the scheduler.
        private static void RunDma(PcAt486Machine machine)
        {
            machine.DeviceScheduler!.ProcessTicks(200);
        }

        // A device that asks for one transfer at a time and drops its request when served.
        private sealed class RecordingDevice : IDmaPeripheral
        {
            private readonly PcAt486Machine _machine;
            private readonly int _channel;

            public RecordingDevice(PcAt486Machine machine, int channel)
            {
                _machine = machine;
                _channel = channel;
            }

            public List<byte> Received { get; } = new List<byte>();

            public Queue<byte> ToSend { get; } = new Queue<byte>();

            public int TerminalCounts { get; private set; }

            public void Request()
            {
                _machine.SetDmaRequest(_channel, true);
            }

            public byte DmaRead()
            {
                _machine.SetDmaRequest(_channel, false);
                return ToSend.Dequeue();
            }

            public void DmaWrite(byte value)
            {
                _machine.SetDmaRequest(_channel, false);
                Received.Add(value);
            }

            public void TerminalCount()
            {
                TerminalCounts++;
            }
        }
    }
}
