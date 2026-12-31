//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using NUnit.Framework;
using RetroCore.CPU.RiscV;
using RetroCore.Testing;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// Break points on a physical address and under one root page table of a RISC-V.
/// </summary>
/// <remarks>
/// Sv39 with two root tables of the same content: the gigabyte at 40000000 and the one at 80000000 are both the memory at
/// 80000000. Vol II "Sv39".
/// </remarks>
[TestFixture]
public sealed class RiscVBoundBreakpointTests
{
    private const uint Memory = 0x8000_0000;
    private const uint Code = 0x4000_4000;
    private const uint Root = 0x8001_0000;
    private const uint OtherRoot = 0x8001_1000;
    private const uint AllOfSupervisor = 0xCF;   // V R W X A D
    private const ulong Sv39 = 8ul << 60;

    /// <summary>
    /// The stops, with the hart's own routines and with generated code.
    /// </summary>
    /// <param name="jit">
    /// Whether generated code is on.
    /// </param>
    [TestCase(false)]
    [TestCase(true)]
    public void ABreakpoint_CanBeOnAPhysicalAddress_AndUnderOneRootTable(bool jit)
    {
        RiscV64Xv6Machine machine = new RiscV64Xv6Machine();
        CpuRiscV cpu = machine.RiscVCpu;
        cpu.Use(new CpuOptions { Jit = jit ? CpuJit.On : CpuJit.Off });
        cpu.JitThreshold = 1;
        for (uint root = Root; root <= OtherRoot; root += OtherRoot - Root)
        {
            machine.Bus.WriteMemory32(root + 8, ((Memory >> 12) << 10) | AllOfSupervisor);
            machine.Bus.WriteMemory32(root + 16, ((Memory >> 12) << 10) | AllOfSupervisor);
        }
        CSRFile csrs = cpu.State.Csrs;
        csrs.Write(CSRFile.PMPADDR0, 0x003F_FFFF_FFFF_FFFFul);
        csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
        csrs.Write(CSRFile.SATP, Sv39 | (Root >> 12));
        cpu.State.PrivMode = CpuStateRiscV.PRIV_S;

        new BoundBreakpointCheck(machine, cpu, LogicalAccessProgram.ForRiscV(Code, Code + 0x4100))
        {
            PhysicalCode = 0x8000_4000,
            SameCode = 0x8000_4000,
            ProgramNow = "root:0x80010000",
            OtherProgram = "root:0x80011000",
            ChangeProgram = () => csrs.Write(CSRFile.SATP, Sv39 | (OtherRoot >> 12)),
        }.Run();
    }
}
