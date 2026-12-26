//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.RiscV;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// An access where nothing is mapped on the virt board is an access fault of its kind, with the
/// address in mtval, as on QEMU's virt board (Vol II "Physical Memory Attributes": an access to
/// a region with no memory behind it raises an access-fault exception).
/// </summary>
/// <remarks>
/// Found by the riscv-arch-test (Exceptions_*, Sv_Exceptions*, PMP_Sm_cfg_A_tor_zero,
/// *_Zicntr), which probes address 0x100 and address 0: before the fix the hart read 0xFF bytes
/// there and dropped the writes.
/// </remarks>
[TestFixture]
public class RiscVVirtNoMemoryTests
{
    private const uint Code = RiscVVirt.RamBase;
    private const ulong Handler = RiscVVirt.RamBase + 0x1000;
    private const uint Nothing = 0x100;          // below the boot ROM at 0x1000: nothing mapped
    private const ulong Untouched = 0x1234;

    private const ulong InstructionAccessFault = 1;
    private const ulong LoadAccessFault = 5;
    private const ulong StoreAccessFault = 7;

    // ld x5, 0(x6)
    private const uint LdX5 = 0x00033283;
    // sw x5, 0(x6)
    private const uint SwX5 = 0x00532023;
    // amoadd.w x5, x7, (x6)
    private const uint AmoAddW = 0x007322AF;
    // lr.w x5, (x6)
    private const uint LrW = 0x100322AF;
    // sc.w x5, x7, (x6)
    private const uint ScW = 0x187322AF;

    private NoMemoryVirt _machine = null!;

    private ref CpuStateRiscV State => ref _machine.RiscVCpu.State;

    [SetUp]
    public void SetUp()
    {
        _machine = new NoMemoryVirt();
        State.Csrs.Write(CSRFile.MTVEC, Handler);
        State.X5 = Untouched;
        State.X6 = Nothing;
        State.X7 = 1;
    }

    [TestCase(LdX5, LoadAccessFault, TestName = "Load_WhereNothingIsMapped_IsALoadAccessFault")]
    [TestCase(SwX5, StoreAccessFault, TestName = "Store_WhereNothingIsMapped_IsAStoreAccessFault")]
    [TestCase(AmoAddW, StoreAccessFault, TestName = "Amo_WhereNothingIsMapped_IsAStoreAmoAccessFault")]
    [TestCase(LrW, LoadAccessFault, TestName = "LoadReserved_WhereNothingIsMapped_IsALoadAccessFault")]
    [TestCase(ScW, StoreAccessFault, TestName = "FailedStoreConditional_WhereNothingIsMapped_IsAStoreAmoAccessFault")]
    public void Access_WhereNothingIsMapped_TrapsWithTheAddress_AndLeavesRdAlone(uint instruction, ulong cause)
    {
        RunOne(instruction);
        Assert.That(State.Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(cause), "mcause");
        Assert.That(State.Csrs.Read(CSRFile.MTVAL), Is.EqualTo((ulong)Nothing), "mtval");
        Assert.That(State.Csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)Code), "mepc");
        Assert.That(State.PC, Is.EqualTo(Handler), "pc = mtvec");
        Assert.That(State.X5, Is.EqualTo(Untouched), "rd");
    }

    [Test]
    public void Fetch_WhereNothingIsMapped_IsAnInstructionAccessFault()
    {
        State.PC = Nothing;
        _machine.RiscVCpu.ExecuteOne();
        Assert.That(State.Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(InstructionAccessFault), "mcause");
        Assert.That(State.Csrs.Read(CSRFile.MTVAL), Is.EqualTo((ulong)Nothing), "mtval");
        Assert.That(State.Csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)Nothing), "mepc");
    }

    [Test]
    public void Load_FromRam_StillWorks_AfterSomethingElseMissedOnTheBus()
    {
        // A read by anything but the hart (a debugger, a test) that finds nothing also calls
        // the bus's unmapped handler. The hart's next access must not take that miss for its own.
        _machine.Bus.ReadMemory(Nothing);
        _machine.Bus.WriteMemory32(RiscVVirt.RamBase + 0x2000, 0xCAFE);
        State.X6 = RiscVVirt.RamBase + 0x2000;
        RunOne(LdX5);
        Assert.That(State.X5, Is.EqualTo(0xCAFEul), "x5");
        Assert.That(State.PC, Is.EqualTo((ulong)Code + 4), "no trap");
    }

    [Test]
    public void Store_ToTheBootRom_IsNotAFault()
    {
        // The boot ROM answers a write by ignoring it, as QEMU's virt mrom does.
        State.X6 = RiscVVirt.BootRomBase;
        RunOne(SwX5);
        Assert.That(State.PC, Is.EqualTo((ulong)Code + 4), "no trap");
    }

    [Test]
    public void IsAddressMapped_SeesRamRomAndDevices_AndNotTheHoles()
    {
        SystemBus.SystemBus bus = (SystemBus.SystemBus)_machine.Bus;
        Assert.That(bus.IsAddressMapped(RiscVVirt.RamBase), Is.True, "RAM");
        Assert.That(bus.IsAddressMapped(RiscVVirt.BootRomBase), Is.True, "boot ROM");
        Assert.That(bus.IsAddressMapped(RiscVVirt.UartBase), Is.True, "UART");
        Assert.That(bus.IsAddressMapped(Nothing), Is.False, "0x100");
        Assert.That(bus.IsAddressMapped(0), Is.False, "0");
    }

    private void RunOne(uint instruction)
    {
        _machine.Bus.WriteMemory32(Code, instruction);
        State.PC = Code;
        _machine.RiscVCpu.ExecuteOne();
    }

    private sealed class NoMemoryVirt : RiscVVirt
    {
        public NoMemoryVirt()
            : base(Xlen.Rv64, RiscV64DebianMachine.Extensions, 16u * 1024 * 1024)
        {
        }
    }
}
