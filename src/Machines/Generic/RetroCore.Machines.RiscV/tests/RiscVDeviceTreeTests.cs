//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Devicetree Specification v0.4, chapter 5 (flattened format); the RISC-V cpu, PLIC, CLINT,
//   ns16550a, virtio,mmio and syscon-poweroff bindings.
//

using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The device tree the virt machine builds: a valid blob that lists exactly the machine's parts.
/// </summary>
/// <remarks>
/// The blob is read back with a small reader that follows chapter 5 of the specification, so
/// these tests check the layout as well as the content.
/// </remarks>
[TestFixture]
public class RiscVDeviceTreeTests
{
    [Test]
    public void Header_IsVersion17_WithEveryBlockInsideTheBlob()
    {
        byte[] blob = new RiscV32BareMachine().DeviceTree.ToArray();
        Assert.That(U32(blob, 0), Is.EqualTo(0xD00DFEEDu), "magic");
        Assert.That(U32(blob, 4), Is.EqualTo((uint)blob.Length), "totalsize");
        Assert.That(U32(blob, 20), Is.EqualTo(17u), "version");
        Assert.That(U32(blob, 24), Is.EqualTo(16u), "last compatible version");
        Assert.That(U32(blob, 16) % 8, Is.EqualTo(0u), "reservation block 8-byte aligned");
        Assert.That(U32(blob, 8) + U32(blob, 36), Is.LessThanOrEqualTo(U32(blob, 12)), "structure before strings");
        Assert.That(U32(blob, 12) + U32(blob, 32), Is.EqualTo((uint)blob.Length), "strings end the blob");
    }

    [Test]
    public void Rv64Xv6Machine_ListsItsHartRamAndDevices()
    {
        RiscV64Xv6Machine machine = new RiscV64Xv6Machine();
        Dictionary<string, Dictionary<string, byte[]>> tree = Read(machine.DeviceTree.ToArray());

        // The hart upstream xv6 is built for: RV64GC, and Sstc for its timer (S extensions follow the Z ones).
        Assert.That(Text(tree["/cpus/cpu@0"]["riscv,isa"]), Is.EqualTo("rv64imafdc_zicntr_zicsr_zifencei_sstc"));
        Assert.That(Text(tree["/cpus/cpu@0"]["mmu-type"]), Is.EqualTo("riscv,sv39"));
        Assert.That(Cells(tree["/cpus"]["timebase-frequency"]), Is.EqualTo(new uint[] { 10_000_000 }));
        Assert.That(Cells(tree["/memory@80000000"]["reg"]), Is.EqualTo(new uint[] { 0, 0x8000_0000, 0, 128u * 1024 * 1024 }));
        Assert.That(Text(tree["/chosen"]["stdout-path"]), Is.EqualTo("/soc/serial@10000000"));
        Assert.That(tree["/chosen"]["rng-seed"].Length, Is.EqualTo(32), "rng-seed, 32 bytes as on QEMU");

        // PLIC context 0 to machine external (11), context 1 to supervisor external (9).
        Assert.That(Cells(tree["/soc/plic@c000000"]["interrupts-extended"]), Is.EqualTo(new uint[] { 1, 11, 1, 9 }));
        Assert.That(Cells(tree["/soc/plic@c000000"]["riscv,ndev"]), Is.EqualTo(new uint[] { 53 }));
        Assert.That(Cells(tree["/soc/clint@2000000"]["interrupts-extended"]), Is.EqualTo(new uint[] { 1, 3, 1, 7 }));
        Assert.That(Cells(tree["/soc/serial@10000000"]["interrupts"]), Is.EqualTo(new uint[] { 10 }));
        Assert.That(Cells(tree["/soc/serial@10000000"]["clock-frequency"]), Is.EqualTo(new uint[] { 3_686_400 }));
        // The RTC as QEMU's virt tree has it.
        Assert.That(Text(tree["/soc/rtc@101000"]["compatible"]), Is.EqualTo("google,goldfish-rtc"));
        Assert.That(Cells(tree["/soc/rtc@101000"]["reg"]), Is.EqualTo(new uint[] { 0, 0x10_1000, 0, 0x1000 }));
        Assert.That(Cells(tree["/soc/rtc@101000"]["interrupts"]), Is.EqualTo(new uint[] { 11 }));
        for (int i = 0; i < 8; i++)
        {
            string node = "/soc/virtio_mmio@" + (0x1000_1000 + i * 0x1000).ToString("x");
            Assert.That(tree.ContainsKey(node), Is.True, node);
            Assert.That(Cells(tree[node]["interrupts"]), Is.EqualTo(new uint[] { (uint)(1 + i) }), node);
        }
        Assert.That(Cells(tree["/soc/poweroff"]["value"]), Is.EqualTo(new uint[] { 0x5555 }));
        Assert.That(Cells(tree["/soc/reboot"]["value"]), Is.EqualTo(new uint[] { 0x7777 }));
    }

    [Test]
    public void HartWithoutS_HasNoMmu_AndNoSupervisorPlicContext()
    {
        Dictionary<string, Dictionary<string, byte[]>> tree = Read(new RiscV32BareMachine().DeviceTree.ToArray());
        Assert.That(Text(tree["/cpus/cpu@0"]["riscv,isa"]), Does.StartWith("rv32imc"));
        Assert.That(Text(tree["/cpus/cpu@0"]["mmu-type"]), Is.EqualTo("riscv,none"));
        Assert.That(Cells(tree["/soc/plic@c000000"]["interrupts-extended"]), Is.EqualTo(new uint[] { 1, 11 }));
    }

    [Test]
    public void Reset_WritesTheTreeBackIntoRam()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        machine.Bus.WriteMemory(machine.DeviceTreeAddress, 0);
        machine.Reset();
        Assert.That(machine.Bus.ReadMemory(machine.DeviceTreeAddress), Is.EqualTo(0xD0));
        Assert.That(machine.DeviceTreeAddress % (2 * 1024 * 1024), Is.EqualTo(0u), "2 MiB aligned");
        Assert.That((ulong)machine.DeviceTreeAddress + (ulong)machine.DeviceTree.Length,
            Is.LessThanOrEqualTo((ulong)RiscVVirt.RamBase + RiscV32BareMachine.RamBytes));
    }

    [Test]
    public void Writer_RefusesAnOpenNode()
    {
        DeviceTreeWriter dt = new DeviceTreeWriter();
        dt.BeginNode(string.Empty);
        Assert.Throws<System.InvalidOperationException>(() => dt.ToArray());
        dt.EndNode();
        Assert.Throws<System.InvalidOperationException>(() => dt.EndNode());
    }

    // Reads every node into path -> property name -> value.
    private static Dictionary<string, Dictionary<string, byte[]>> Read(byte[] blob)
    {
        Dictionary<string, Dictionary<string, byte[]>> nodes = new Dictionary<string, Dictionary<string, byte[]>>();
        int structure = (int)U32(blob, 8);
        int strings = (int)U32(blob, 12);
        List<string> path = new List<string>();
        Dictionary<string, byte[]>? current = null;
        int at = structure;
        while (true)
        {
            uint token = U32(blob, at);
            at += 4;
            if (token == 1)
            {
                int end = at;
                while (blob[end] != 0) end++;
                path.Add(Encoding.ASCII.GetString(blob, at, end - at));
                at = (end + 1 + 3) & ~3;
                string name = path.Count == 1 ? "/" : "/" + string.Join("/", path.GetRange(1, path.Count - 1));
                current = new Dictionary<string, byte[]>();
                nodes.Add(name, current);
            }
            else if (token == 3)
            {
                int length = (int)U32(blob, at);
                int nameOffset = (int)U32(blob, at + 4);
                at += 8;
                int nameEnd = strings + nameOffset;
                while (blob[nameEnd] != 0) nameEnd++;
                byte[] value = new byte[length];
                System.Array.Copy(blob, at, value, 0, length);
                current![Encoding.ASCII.GetString(blob, strings + nameOffset, nameEnd - strings - nameOffset)] = value;
                at = (at + length + 3) & ~3;
            }
            else if (token == 2)
            {
                path.RemoveAt(path.Count - 1);
                string parent = path.Count <= 1 ? "/" : "/" + string.Join("/", path.GetRange(1, path.Count - 1));
                current = path.Count == 0 ? null : nodes[parent];
            }
            else if (token == 9)
            {
                break;
            }
            else
            {
                Assert.Fail("unknown token " + token + " at " + (at - 4));
            }
        }
        Assert.That(path.Count, Is.EqualTo(0), "every node closed");
        return nodes;
    }

    private static uint U32(byte[] blob, int offset)
        => (uint)(blob[offset] << 24 | blob[offset + 1] << 16 | blob[offset + 2] << 8 | blob[offset + 3]);

    private static uint[] Cells(byte[] value)
    {
        uint[] cells = new uint[value.Length / 4];
        for (int i = 0; i < cells.Length; i++) cells[i] = U32(value, i * 4);
        return cells;
    }

    // A one-string property, without its terminating NUL.
    private static string Text(byte[] value) => Encoding.ASCII.GetString(value, 0, value.Length - 1);
}
