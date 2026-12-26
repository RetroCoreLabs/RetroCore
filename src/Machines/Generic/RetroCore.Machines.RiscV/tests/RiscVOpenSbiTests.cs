//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// Gate for plan Phase 4, first step: OpenSBI fw_jump starts on the virt machine and reports
/// the platform and hart exactly as it does on QEMU with the same device tree.
/// </summary>
/// <remarks>
/// OpenSBI finds most of what it prints by probing the hart: the privilege version, the ISA
/// extensions, the PMP entries and their granularity, the counters, the debug triggers and the
/// delegation bits. So the report checks those CSRs as well as the console.
/// <para>
/// The expected text is QEMU 11's: qemu-system-riscv64 -machine virt -cpu rv64 with F, D, V, H,
/// the Zb* group and the other optional extensions switched off, -smp 1 -m 128M -bios
/// fw_jump-rv64.bin -dtb set to the tree this machine builds, so both read the same tree.
/// </para>
/// <para>
/// One line differs, on purpose: OpenSBI writes medeleg bit 18 (software check, from the
/// Zicfilp and Zicfiss extensions) and reports what it reads back. QEMU's hart keeps the bit;
/// ours keeps it read-only zero because it does not raise that exception (medeleg is WARL, so
/// both are legal). The CPU test Medeleg_AllOnes_ReadsBackTheCausesThisHartRaises pins our
/// mask. When the hart gains software-check exceptions, the bit becomes writable and this
/// difference goes.
/// </para>
/// </remarks>
[TestFixture]
public class RiscVOpenSbiTests
{
    private const string Expected =
        "\n" +
        "OpenSBI v1.7\n" +
        "   ____                    _____ ____ _____\n" +
        "  / __ \\                  / ____|  _ \\_   _|\n" +
        " | |  | |_ __   ___ _ __ | (___ | |_) || |\n" +
        " | |  | | '_ \\ / _ \\ '_ \\ \\___ \\|  _ < | |\n" +
        " | |__| | |_) |  __/ | | |____) | |_) || |_\n" +
        "  \\____/| .__/ \\___|_| |_|_____/|____/_____|\n" +
        "        | |\n" +
        "        |_|\n" +
        "\n" +
        "Platform Name               : riscv-virtio,retrocore\n" +
        "Platform Features           : medeleg\n" +
        "Platform HART Count         : 1\n" +
        "Platform IPI Device         : aclint-mswi\n" +
        "Platform Timer Device       : aclint-mtimer @ 10000000Hz\n" +
        "Platform Console Device     : uart8250\n" +
        "Platform HSM Device         : ---\n" +
        "Platform PMU Device         : ---\n" +
        "Platform Reboot Device      : syscon-reboot\n" +
        "Platform Shutdown Device    : syscon-poweroff\n" +
        "Platform Suspend Device     : ---\n" +
        "Platform CPPC Device        : ---\n" +
        "Firmware Base               : 0x80000000\n" +
        "Firmware Size               : 317 KB\n" +
        "Firmware RW Offset          : 0x40000\n" +
        "Firmware RW Size            : 61 KB\n" +
        "Firmware Heap Offset        : 0x46000\n" +
        "Firmware Heap Size          : 37 KB (total), 2 KB (reserved), 11 KB (used), 23 KB (free)\n" +
        "Firmware Scratch Size       : 4096 B (total), 400 B (used), 3696 B (free)\n" +
        "Runtime SBI Version         : 3.0\n" +
        "Standard SBI Extensions     : time,rfnc,ipi,base,hsm,srst,pmu,dbcn,fwft,legacy,dbtr,sse\n" +
        "Experimental SBI Extensions : none\n" +
        "\n" +
        "Domain0 Name                : root\n" +
        "Domain0 Boot HART           : 0\n" +
        "Domain0 HARTs               : 0*\n" +
        "Domain0 Region00            : 0x0000000000100000-0x0000000000100fff M: (I,R,W) S/U: (R,W)\n" +
        "Domain0 Region01            : 0x0000000010000000-0x0000000010000fff M: (I,R,W) S/U: (R,W)\n" +
        "Domain0 Region02            : 0x0000000002000000-0x000000000200ffff M: (I,R,W) S/U: ()\n" +
        "Domain0 Region03            : 0x000000000c200000-0x000000000c20ffff M: (I,R,W) S/U: (R,W)\n" +
        "Domain0 Region04            : 0x0000000080040000-0x000000008004ffff M: (R,W) S/U: ()\n" +
        "Domain0 Region05            : 0x0000000080000000-0x000000008003ffff M: (R,X) S/U: ()\n" +
        "Domain0 Region06            : 0x000000000c000000-0x000000000c1fffff M: (I,R,W) S/U: (R,W)\n" +
        "Domain0 Region07            : 0x0000000000000000-0xffffffffffffffff M: () S/U: (R,W,X)\n" +
        "Domain0 Next Address        : 0x0000000080200000\n" +
        "Domain0 Next Arg1           : 0x0000000082200000\n" +
        "Domain0 Next Mode           : S-mode\n" +
        "Domain0 SysReset            : yes\n" +
        "Domain0 SysSuspend          : yes\n" +
        "\n" +
        "Boot HART ID                : 0\n" +
        "Boot HART Domain            : root\n" +
        "Boot HART Priv Version      : v1.12\n" +
        "Boot HART Base ISA          : rv64imac\n" +
        "Boot HART ISA Extensions    : zicntr,zihpm,sdtrig\n" +
        "Boot HART PMP Count         : 16\n" +
        "Boot HART PMP Granularity   : 2 bits\n" +
        "Boot HART PMP Address Bits  : 54\n" +
        "Boot HART MHPM Info         : 16 (0x0007fff8)\n" +
        "Boot HART Debug Triggers    : 2 triggers\n" +
        "Boot HART MIDELEG           : 0x0000000000000222\n" +
        "Boot HART MEDELEG           : " + QemuMedeleg + "\n";

    // QEMU's medeleg after OpenSBI's write, and ours: the same without bit 18.
    private const string QemuMedeleg = "0x000000000004b109";
    private const string OurMedeleg = "0x000000000000b109";

    [Test]
    public void OpenSbi_ReportsThePlatformAndHart_AsOnQemu()
    {
        string firmware = Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), "opensbi", "fw_jump-rv64.bin");
        Assert.That(File.Exists(firmware), Is.True, "image missing: " + firmware + " - run src/eng/scripts/riscv/build-guests.ps1 -Only opensbi");

        Rv64Machine machine = new Rv64Machine();
        machine.LoadImage(File.ReadAllBytes(firmware), RiscVVirt.RamBase, true);
        StringBuilder text = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);

        for (int slice = 0; slice < 200 && !text.ToString().Contains("MEDELEG"); slice++)
        {
            machine.Run(1_000_000);
        }
        string got = text.ToString();
        int end = got.IndexOf("MEDELEG", System.StringComparison.Ordinal);
        if (end >= 0) end = got.IndexOf('\n', end) + 1;
        // OpenSBI ends every line with CR LF on the wire, as QEMU shows too.
        string expected = Expected.Replace(QemuMedeleg, OurMedeleg).Replace("\n", "\r\n");
        Assert.That(end > 0 ? got.Substring(0, end) : got, Is.EqualTo(expected));
    }

    // RV64IMAC with S, the counters and the hardware performance monitor, 128 MiB: the hart
    // QEMU runs above.
    private sealed class Rv64Machine : RiscVVirt
    {
        public Rv64Machine()
            : base(Xlen.Rv64,
                   IsaExtensions.M | IsaExtensions.A | IsaExtensions.C | IsaExtensions.S |
                   IsaExtensions.Zifencei | IsaExtensions.Zicntr | IsaExtensions.Zihpm,
                   128u * 1024 * 1024)
        {
        }
    }
}
