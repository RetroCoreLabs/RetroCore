//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Virtual I/O Device (VIRTIO) Version 1.2, section 4.2.2 (MMIO device register layout),
//   2.7 (split virtqueues), 5.2 (block device).
//   SiFive Interrupt Cookbook / PLIC: priority at 4 x source, enable at 0x2000 + 0x80 x context,
//   threshold at 0x200000 + 0x1000 x context.
//

using System.IO;
using RetroCore.Chips.VirtIO;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The virtio-mmio slots of the virt machine: where they sit, what they report, and one
/// disk read served end to end through guest RAM and the PLIC.
/// </summary>
/// <remarks>
/// The requests here are written into RAM and the registers through the system bus, as a
/// driver would. The guest gate is xv6, which reads and writes its file system through the
/// same disk.
/// </remarks>
[TestFixture]
public class RiscVVirtVirtioTests
{
    private const uint MagicValue = 0x000;
    private const uint Version = 0x004;
    private const uint DeviceId = 0x008;
    private const uint QueueSel = 0x030;
    private const uint QueueNumMax = 0x034;
    private const uint QueueNum = 0x038;
    private const uint QueueReady = 0x044;
    private const uint QueueNotify = 0x050;
    private const uint InterruptStatus = 0x060;
    private const uint InterruptAck = 0x064;
    private const uint Status = 0x070;
    private const uint DriverFeatures = 0x020;
    private const uint DriverFeaturesSel = 0x024;
    private const uint QueueDescLow = 0x080;
    private const uint QueueDriverLow = 0x090;
    private const uint QueueDeviceLow = 0x0A0;
    private const uint Config = 0x100;

    private const uint Desc = RiscVVirt.RamBase + 0x10000;
    private const uint Avail = RiscVVirt.RamBase + 0x11000;
    private const uint Used = RiscVVirt.RamBase + 0x12000;
    private const uint Header = RiscVVirt.RamBase + 0x13000;
    private const uint Data = RiscVVirt.RamBase + 0x14000;
    private const uint StatusByte = RiscVVirt.RamBase + 0x15000;

    [Test]
    public void Slots_SitFourKiBApart_DiskNetAndRngInTheFirstThree_OthersEmpty()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        for (int i = 0; i < RiscVVirt.VirtioSlots; i++)
        {
            uint slot = RiscVVirt.VirtioBase + (uint)i * 0x1000;
            // Device ID 2 is a block device, 1 a network card, 4 an entropy source, 0 an empty slot.
            uint expected = i == 0 ? 2u : i == RiscVVirt.NetSlot ? 1u : i == RiscVVirt.RngSlot ? 4u : 0u;
            Assert.That(Read32(machine, slot + MagicValue), Is.EqualTo(0x74726976u), "magic, slot " + i);
            Assert.That(Read32(machine, slot + Version), Is.EqualTo(2u), "version, slot " + i);
            Assert.That(Read32(machine, slot + DeviceId), Is.EqualTo(expected), "device ID, slot " + i);
        }
    }

    [Test]
    public void Disk_MountedThroughTheStorageSlot_ReportsItsCapacity()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        Assert.That(Read32(machine, RiscVVirt.VirtioBase + Config), Is.EqualTo(0u), "no disk, capacity 0");
        Assert.That(machine.Mount(RiscVVirt.DiskSlot, 0, new MemoryStream(new byte[64 * 512]), "test.img", false), Is.True);
        Assert.That(Read32(machine, RiscVVirt.VirtioBase + Config), Is.EqualTo(64u));
        Assert.That(Read32(machine, RiscVVirt.VirtioBase + Config + 4), Is.EqualTo(0u));
    }

    [Test]
    public void Disk_ReadRequest_FillsGuestRam_AndRaisesPlicSourceOneOnTheSupervisorContext()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        byte[] image = new byte[16 * 512];
        for (int i = 0; i < image.Length; i++) image[i] = (byte)(i * 7 + (i >> 9));
        Assert.That(machine.Mount(RiscVVirt.DiskSlot, 0, new MemoryStream(image), "test.img", false), Is.True);

        // PLIC: source 1 priority 1, enabled on context 1 (S-mode), threshold 0.
        Write32(machine, RiscVVirt.PlicBase + 4 * (uint)RiscVVirt.VirtioIrq, 1);
        Write32(machine, RiscVVirt.PlicBase + 0x2000 + 0x80, 1u << RiscVVirt.VirtioIrq);
        Write32(machine, RiscVVirt.PlicBase + 0x201000, 0);

        uint slot = RiscVVirt.VirtioBase;
        Write32(machine, slot + Status, 0);
        Write32(machine, slot + Status, 1 | 2);
        Write32(machine, slot + DriverFeaturesSel, 1);
        Write32(machine, slot + DriverFeatures, 1);         // VERSION_1, bit 32
        Write32(machine, slot + Status, 1 | 2 | 8);
        Assert.That(Read32(machine, slot + Status) & 8, Is.EqualTo(8u), "FEATURES_OK kept");

        Write32(machine, slot + QueueSel, 0);
        Assert.That(Read32(machine, slot + QueueNumMax), Is.EqualTo(256u));
        Write32(machine, slot + QueueNum, 8);
        Write32(machine, slot + QueueDescLow, Desc);
        Write32(machine, slot + QueueDriverLow, Avail);
        Write32(machine, slot + QueueDeviceLow, Used);
        Write32(machine, slot + QueueReady, 1);
        Write32(machine, slot + Status, 1 | 2 | 8 | 4);

        // Read sector 3 into Data: header (readable), 512 data bytes and the status byte (writable).
        Write32(machine, Header, VirtioBlk.TypeIn);
        Write32(machine, Header + 4, 0);
        Write32(machine, Header + 8, 3);
        Write32(machine, Header + 12, 0);
        WriteDesc(machine, 0, Header, 16, 1, 1);
        WriteDesc(machine, 1, Data, 512, 1 | 2, 2);
        WriteDesc(machine, 2, StatusByte, 1, 2, 0);
        machine.Bus.WriteMemory(StatusByte, 0xFF);
        Write16(machine, Avail, 0);                         // flags
        Write16(machine, Avail + 4, 0);                     // ring[0] = descriptor 0
        Write16(machine, Avail + 2, 1);                     // idx

        Assert.That(machine.Plic.IsAsserted(1), Is.False);
        // The disk is a bus master: whoever listens on the bus hears its reads of the queue and the
        // request, and every byte it stores.
        int headerRead = 0, dataWritten = 0, statusWritten = 0;
        machine.Bus.MemoryAccessed += (address, _, _, isWrite, _, _) =>
        {
            if (!isWrite && address >= Header && address < Header + 16) headerRead++;
            if (isWrite && address >= Data && address < Data + 512) dataWritten++;
            if (isWrite && address == StatusByte) statusWritten++;
        };
        Write32(machine, slot + QueueNotify, 0);
        Assert.That((headerRead, dataWritten, statusWritten), Is.EqualTo((16, 512, 1)), "bytes heard on the bus");

        for (int i = 0; i < 512; i++)
        {
            if (machine.Bus.ReadMemory(Data + (uint)i) != image[3 * 512 + i])
            {
                Assert.Fail("byte " + i + " of sector 3 differs");
            }
        }
        Assert.That(machine.Bus.ReadMemory(StatusByte), Is.EqualTo(VirtioBlk.StatusOk));
        Assert.That(Read16(machine, Used + 2), Is.EqualTo(1), "used idx");
        Assert.That(Read32(machine, Used + 4), Is.EqualTo(0u), "used id = head descriptor");
        Assert.That(Read32(machine, Used + 8), Is.EqualTo(513u), "used len = data + status");
        Assert.That(Read32(machine, slot + InterruptStatus), Is.EqualTo(1u));
        Assert.That(machine.Plic.IsAsserted(1), Is.True, "PLIC context 1 sees source 1");

        Write32(machine, slot + InterruptAck, 1);
        Assert.That(Read32(machine, slot + InterruptStatus), Is.EqualTo(0u));
    }

    [Test]
    public void Reset_PutsEveryTransportBackToStatusZero()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        Write32(machine, RiscVVirt.VirtioBase + Status, 1 | 2);
        Assert.That(Read32(machine, RiscVVirt.VirtioBase + Status), Is.EqualTo(3u));
        machine.Reset();
        Assert.That(Read32(machine, RiscVVirt.VirtioBase + Status), Is.EqualTo(0u));
    }

    [Test]
    public void Dma_OutsideRam_SetsNeedsReset()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        Assert.That(machine.Mount(RiscVVirt.DiskSlot, 0, new MemoryStream(new byte[8 * 512]), "test.img", false), Is.True);
        uint slot = RiscVVirt.VirtioBase;
        Write32(machine, slot + Status, 1 | 2);
        Write32(machine, slot + DriverFeaturesSel, 1);
        Write32(machine, slot + DriverFeatures, 1);
        Write32(machine, slot + Status, 1 | 2 | 8);
        Write32(machine, slot + QueueNum, 8);
        Write32(machine, slot + QueueDescLow, 0x2000);     // below RAM: not reachable by DMA
        Write32(machine, slot + QueueDriverLow, Avail);
        Write32(machine, slot + QueueDeviceLow, Used);
        Write32(machine, slot + QueueReady, 1);
        Write32(machine, slot + Status, 1 | 2 | 8 | 4);
        Write16(machine, Avail + 4, 0);
        Write16(machine, Avail + 2, 1);
        Write32(machine, slot + QueueNotify, 0);
        Assert.That(Read32(machine, slot + Status) & 0x40, Is.EqualTo(0x40u), "DEVICE_NEEDS_RESET");
    }

    private static void WriteDesc(RiscV32BareMachine machine, int index, uint address, uint length, ushort flags, ushort next)
    {
        uint at = Desc + (uint)index * 16;
        Write32(machine, at, address);
        Write32(machine, at + 4, 0);
        Write32(machine, at + 8, length);
        Write16(machine, at + 12, flags);
        Write16(machine, at + 14, next);
    }

    // Little-endian, lowest address first, as a RISC-V store reaches the bus.
    private static void Write32(RiscV32BareMachine machine, uint address, uint value)
    {
        for (int i = 0; i < 4; i++) machine.Bus.WriteMemory(address + (uint)i, (byte)(value >> (8 * i)));
    }

    private static void Write16(RiscV32BareMachine machine, uint address, ushort value)
    {
        machine.Bus.WriteMemory(address, (byte)value);
        machine.Bus.WriteMemory(address + 1, (byte)(value >> 8));
    }

    private static uint Read32(RiscV32BareMachine machine, uint address)
    {
        uint value = 0;
        for (int i = 0; i < 4; i++) value |= (uint)machine.Bus.ReadMemory(address + (uint)i) << (8 * i);
        return value;
    }

    private static int Read16(RiscV32BareMachine machine, uint address)
        => machine.Bus.ReadMemory(address) | (machine.Bus.ReadMemory(address + 1) << 8);
}
