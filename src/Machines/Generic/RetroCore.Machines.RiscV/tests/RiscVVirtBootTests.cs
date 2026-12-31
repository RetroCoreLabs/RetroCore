//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.Chips.RiscV;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// Gates for plan Phase 2: hello prints on the wire, the boot ROM hands over as QEMU's does,
/// and the FreeRTOS QEMU virt demo runs with QEMU's transcript and timing.
/// </summary>
[TestFixture]
public class RiscVVirtBootTests
{
    private static string Asset(string name) => Path.Combine(TestContext.CurrentContext.TestDirectory, "assets", "hello", name);

    /// <summary>
    /// The guest's power-off through the test device raises the shared signal
    /// (IGuestPowerOff, Nuget/TODO.md item 21) once, and the machine's own flag says the same.
    /// </summary>
    [Test]
    public void Hello_Rv32_PowerOff_RaisesTheSharedSignalOnce()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        RetroCore.Abstractions.Machines.IGuestPowerOff power = machine;
        List<string> reasons = new List<string>();
        power.OnGuestPoweredOff += (m, reason) =>
        {
            Assert.That(m, Is.SameAs(machine));
            reasons.Add(reason);
        };
        Assert.That(machine.TryLoadFile(Asset("hello-rv32.elf")), Is.True);
        Assert.That(power.GuestPoweredOff, Is.False, "on before the program runs");

        RunCapturing(machine, 100_000);

        Assert.That(reasons, Is.EqualTo(new[] { "the test device's poweroff" }), "raised once, for a pass");
        Assert.That(power.GuestPoweredOff, Is.True);
        Assert.That(machine.PoweredOff, Is.True, "the machine's own flag is the same one");
        Assert.That(machine.Run(1000), Is.EqualTo(0), "it runs no more");
        Assert.That(reasons.Count, Is.EqualTo(1));
    }

    [Test]
    public void Hello_Rv32_PrintsHelloOnTheUart_ThenPowersOff()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        Assert.That(machine.TryLoadFile(Asset("hello-rv32.elf")), Is.True);
        string text = RunCapturing(machine, 100_000);
        Assert.That(text, Is.EqualTo("Hello\n"));
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(machine.PowerOffRequest, Is.EqualTo(SiFiveTestRequest.Pass));
    }

    [Test]
    public void Hello_Rv64_PrintsHelloOnTheUart_ThenPowersOff()
    {
        Rv64Virt machine = new Rv64Virt();
        Assert.That(machine.TryLoadFile(Asset("hello-rv64.elf")), Is.True);
        string text = RunCapturing(machine, 100_000);
        Assert.That(text, Is.EqualTo("Hello\n"));
        Assert.That(machine.PoweredOff, Is.True);
    }

    [Test]
    public void Hello_Rv64Elf_OnRv32Machine_IsRefused()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        Assert.Throws<System.InvalidOperationException>(() => machine.TryLoadFile(Asset("hello-rv64.elf")));
    }

    [Test]
    public void BootRom_PutsHartIdAndDeviceTreeInA0A1_AndJumpsToTheEntry()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        machine.TryLoadFile(Asset("hello-rv32.elf"));
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo((ulong)RiscVVirt.BootRomBase));
        machine.RiscVCpu.State.X10 = 0x1234;
        machine.RiscVCpu.State.X11 = 0x1234;
        for (int i = 0; i < 5; i++) machine.RiscVCpu.ExecuteOne();
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo(machine.EntryPoint));
        Assert.That(machine.RiscVCpu.State.X10, Is.EqualTo(0ul), "a0 = mhartid");
        Assert.That((uint)machine.RiscVCpu.State.X11, Is.EqualTo(machine.DeviceTreeAddress), "a1 = device tree address (RV32: the low 32 bits)");
        Assert.That(machine.Bus.ReadMemory(machine.DeviceTreeAddress), Is.EqualTo(0xD0), "the tree is in RAM: magic D00DFEED, big-endian");
        Assert.That(machine.Bus.ReadMemory(machine.DeviceTreeAddress + 3), Is.EqualTo(0xED));
    }

    [Test]
    public void BootRom_Rv64_DoesNotSignExtendTheEntry()
    {
        Rv64Virt machine = new Rv64Virt();
        machine.TryLoadFile(Asset("hello-rv64.elf"));
        for (int i = 0; i < 5; i++) machine.RiscVCpu.ExecuteOne();
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo(0x8000_0000ul));
    }

    [Test]
    public void TimeCsr_ReadsTheClintMtime()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        machine.Run(1000);   // empty RAM: the hart traps around, mtime still counts
        ulong mtime = machine.Clint.Mtime;
        ulong time = machine.RiscVCpu.State.Csrs.Read(CSRFile.TIME);
        Assert.That(mtime, Is.GreaterThanOrEqualTo(1000ul));
        Assert.That(time, Is.EqualTo(mtime));
    }

    [Test]
    public void TypedBytes_ReachTheGuestThroughTheUart()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        machine.PrimaryConsole.TryWriteByte((byte)'x');
        machine.Run(10);
        Assert.That(machine.Uart.ReadByte(RiscVVirt.UartBase + 5) & 1, Is.EqualTo(1), "LSR.DR");
        Assert.That(machine.Uart.ReadByte(RiscVVirt.UartBase), Is.EqualTo((byte)'x'));
    }

    [Test]
    public void OneTypedByte_BelowTheFifoTriggerLevel_InterruptsAfterTheCharacterTimeout()
    {
        // What Linux's 8250 driver sets up: 115200 baud from 3.6864 MHz (divisor 2), 8N1,
        // FIFOs on with the receive trigger at 8 bytes, receive interrupt enabled.
        RiscV32BareMachine machine = new RiscV32BareMachine();
        uint u = RiscVVirt.UartBase;
        machine.Uart.WriteByte(u + 3, 0x80);
        machine.Uart.WriteByte(u + 0, 2);
        machine.Uart.WriteByte(u + 1, 0);
        machine.Uart.WriteByte(u + 3, 0x03);
        machine.Uart.WriteByte(u + 2, 0x81);
        machine.Uart.WriteByte(u + 1, 0x01);

        machine.PrimaryConsole.TryWriteByte((byte)'x');
        machine.Run(100);
        Assert.That(machine.Uart.InterruptAsserted, Is.False, "one byte is below the trigger level");

        // Four characters of 10 bits at 115200 baud: 347.2 us, 3473 cycles of the 10 MHz clock.
        machine.Run(3500);
        Assert.That(machine.Uart.InterruptAsserted, Is.True, "character timeout");
        Assert.That(machine.Uart.ReadByte(u + 2), Is.EqualTo(0xCC));
        Assert.That(machine.Uart.ReadByte(u), Is.EqualTo((byte)'x'));
        Assert.That(machine.Uart.InterruptAsserted, Is.False);
    }

    // The QEMU transcript (qemu-system-riscv32 -machine virt -bios none -smp 1 -kernel RTOSDemo.axf):
    // the banner, then one Tx/Rx pair per second from vTaskDelayUntil(1000 ms).
    private const string FreeRtosExpected =
        "Hello FreeRTOS!\n" +
        "0: Tx: Transfer1\n" +
        "0: Rx: Blink1\n" +
        "0: Tx: Transfer2\n" +
        "0: Rx: Blink2\n" +
        "0: Tx: Transfer1\n";

    [Test]
    public void FreeRtos_PrintsQemusTranscript_OneTransferPerSecond()
    {
        string demo = RiscV32RtosMachine.DemoPath();
        Assert.That(File.Exists(demo), Is.True,
            "image missing: " + demo + " - run src/eng/scripts/riscv/build-guests.ps1 -Only freertos");

        RiscV32RtosMachine machine = new RiscV32RtosMachine();
        StringBuilder text = new StringBuilder();
        List<ulong> txTimes = new List<ulong>();
        machine.PrimaryConsole.OnByteOutput += b =>
        {
            text.Append((char)b);
            // Note mtime as each "Tx" line ends.
            if (b == '\n')
            {
                string sofar = text.ToString();
                if (sofar.EndsWith("Transfer1\n") || sofar.EndsWith("Transfer2\n")) txTimes.Add(machine.Clint.Mtime);
            }
        };

        // Three seconds of guest time at 10 MHz, in slices so the run stops once the text is there.
        for (int slice = 0; slice < 40 && text.Length < FreeRtosExpected.Length; slice++)
        {
            machine.Run(1_000_000);
        }

        Assert.That(text.ToString(), Does.StartWith(FreeRtosExpected));
        Assert.That(txTimes.Count, Is.GreaterThanOrEqualTo(3));
        // 1000 ticks of 1 ms each = 10,000,000 mtime ticks, give or take the printing.
        for (int i = 1; i < txTimes.Count; i++)
        {
            long gap = (long)(txTimes[i] - txTimes[i - 1]);
            Assert.That(gap, Is.InRange(9_990_000L, 10_010_000L), "Tx " + i);
        }
    }

    [Test]
    public void PlicContext1_DrivesSeip_OnAHartWithS()
    {
        Rv64Virt machine = new Rv64Virt(RiscV32BareMachine.Extensions | IsaExtensions.S);
        EnableUartInContext(machine, 1);
        machine.Plic.SetLine(RiscVVirt.UartIrq, true);
        ulong mip = machine.RiscVCpu.State.Csrs.Read(CSRFile.MIP);
        Assert.That(mip & CSRFile.MIP_SEIP, Is.Not.EqualTo(0ul), "context 1 -> SEIP");
        Assert.That(mip & CSRFile.MIP_MEIP, Is.EqualTo(0ul), "context 0 has the source disabled");

        machine.Plic.SetLine(RiscVVirt.UartIrq, false);
        Assert.That(machine.RiscVCpu.State.Csrs.Read(CSRFile.MIP) & CSRFile.MIP_SEIP, Is.EqualTo(0ul), "line low -> SEIP clear");
    }

    [Test]
    public void PlicContext1_ChangesNothing_OnAHartWithoutS()
    {
        Rv64Virt machine = new Rv64Virt(RiscV32BareMachine.Extensions);
        EnableUartInContext(machine, 1);
        machine.Plic.SetLine(RiscVVirt.UartIrq, true);
        Assert.That(machine.Plic.IsAsserted(1), Is.True, "the PLIC output is high");
        Assert.That(machine.RiscVCpu.State.Csrs.Read(CSRFile.MIP) & (CSRFile.MIP_SEIP | CSRFile.MIP_MEIP), Is.EqualTo(0ul));
    }

    // A timer loop: mtimecmp = mtime + 777, WFI, count the wake in s0, again. mstatus.MIE is
    // clear, so WFI wakes on the enabled MTIP and runs on without a trap.
    private static readonly uint[] s_timerLoop =
    {
        0x0200C337,   // lui   t1, 0x0200C
        0xFF830313,   // addi  t1, t1, -8         t1 = mtime, 0x0200BFF8
        0x02004E37,   // lui   t3, 0x02004        t3 = mtimecmp of hart 0
        0x08000293,   // li    t0, 0x80
        0x30429073,   // csrw  mie, t0            MTIE
        0x00033383,   // loop: ld t2, 0(t1)
        0x30938393,   // addi  t2, t2, 777
        0x007E3023,   // sd    t2, 0(t3)
        0x10500073,   // wfi
        0x00140413,   // addi  s0, s0, 1
        0xFEDFF06F,   // j     loop
    };

    [TestCase(1, 300_000)]
    [TestCase(100, 1_000_000)]
    public void IdleSkip_LandsWhereSingleSteps_Land(int cyclesPerTick, int cycles)
    {
        // Run(1) never skips (its batch has no room), so stepping one cycle at a time is the
        // reference the skipping Run must match exactly.
        Rv64Virt skipping = TimerLoopMachine(cyclesPerTick);
        Rv64Virt stepping = TimerLoopMachine(cyclesPerTick);

        Assert.That(skipping.Run(cycles), Is.EqualTo((long)cycles));
        for (int i = 0; i < cycles; i++) stepping.Run(1);

        CpuStateRiscV a = skipping.RiscVCpu.State;
        CpuStateRiscV b = stepping.RiscVCpu.State;
        Assert.That(b.X8, Is.GreaterThan(1ul), "the loop woke more than once");
        Assert.That(skipping.RiscVCpu.TotalCycles, Is.EqualTo(stepping.RiscVCpu.TotalCycles));
        Assert.That(skipping.Clint.Mtime, Is.EqualTo(stepping.Clint.Mtime));
        Assert.That(a.X8, Is.EqualTo(b.X8), "wakes");
        Assert.That(a.PC, Is.EqualTo(b.PC));
        Assert.That(a.stopMode, Is.EqualTo(b.stopMode));
        Assert.That(a.Csrs.Minstret, Is.EqualTo(b.Csrs.Minstret));
        Assert.That(a.Csrs.Mcycle, Is.EqualTo(b.Csrs.Mcycle));
    }

    [Test]
    public void CyclesPerTick_DividesTheCpuClockDownToTheTimebase()
    {
        Rv64Virt machine = new Rv64Virt(RiscV32BareMachine.Extensions, 100);
        machine.Run(1000);   // empty RAM: the hart traps around, mtime still counts
        Assert.That(machine.Clint.Mtime, Is.EqualTo((ulong)machine.RiscVCpu.TotalCycles / 100));
        Assert.That(machine.CpuHz, Is.EqualTo(1_000_000_000d));
    }

    [Test]
    public void CyclesPerTick_ThatDoesNotDivide100_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Rv64Virt(RiscV32BareMachine.Extensions, 3));
    }

    [Test]
    public void RtcBase_FixedTime_IsWhatTheRtcReadsBeforeTheMachineRuns()
    {
        Rv64Virt machine = new Rv64Virt(RiscV32BareMachine.Extensions);
        machine.ConfigureFromArgs(new[] { "--rtc-base=2000-01-01T00:00:00Z" });
        Assert.That(machine.Rtc.Now, Is.EqualTo(946_684_800ul * 1_000_000_000ul));
    }

    [Test]
    public void RtcBase_Host_IsTheHostClock()
    {
        ulong before = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds() * 1_000_000_000ul;
        Rv64Virt machine = new Rv64Virt(RiscV32BareMachine.Extensions);
        machine.ConfigureFromArgs(new[] { "--rtc-base=host" });
        Assert.That(machine.Rtc.Now, Is.GreaterThanOrEqualTo(before));
        Assert.That(machine.Rtc.Now, Is.LessThan(before + 60ul * 1_000_000_000ul));
    }

    [TestCase("yesterday")]
    [TestCase("2000-01-01")]
    [TestCase("1969-12-31T23:59:59Z")]
    public void RtcBase_NotHostNorAUtcTimeFrom1970_IsRefused(string value)
    {
        Rv64Virt machine = new Rv64Virt(RiscV32BareMachine.Extensions);
        Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--rtc-base=" + value }));
    }

    [Test]
    public void Net_AnUnknownValue_IsRefusedTheSameWayAsOnEveryMachine()
    {
        // The shared EthernetManager.ApplyHostNetworking refuses it; the Sun-3 does the same.
        Rv64Virt machine = new Rv64Virt(RiscV32BareMachine.Extensions);
        ArgumentException? ex = Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--net=slirp" }));
        Assert.That(ex!.Message, Does.Contain("Unknown net value 'slirp'"));
    }

    [Test]
    public void Jit_Option_SwitchesTheCpusJitOnAndOff()
    {
        if (!RetroCore.NativeCode.ExecutableMemory.IsSupported) Assert.Fail("the JIT runs only on x86-64 Windows and Linux; this host is neither");
        Rv64Virt machine = new Rv64Virt(RiscV32BareMachine.Extensions);
        Assert.That(machine.RiscVCpu.RunsAs.Jit, Is.EqualTo(CpuJitState.Off), "off by default");
        machine.ConfigureFromArgs(new[] { "--jit=true" });
        Assert.That(machine.RiscVCpu.RunsAs.Jit, Is.EqualTo(CpuJitState.On));
        machine.ConfigureFromArgs(new[] { "--jit=FALSE" });
        Assert.That(machine.RiscVCpu.RunsAs.Jit, Is.EqualTo(CpuJitState.Off));
    }

    [TestCase("yes")]
    [TestCase("")]
    [TestCase("1")]
    public void Jit_Option_NotTrueOrFalse_IsRefused(string value)
    {
        Rv64Virt machine = new Rv64Virt(RiscV32BareMachine.Extensions);
        Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--jit=" + value }));
    }

    [Test]
    public void Jit_Option_IsDeclaredForEveryRiscVMachine_AsABoolThatIsOffByDefault()
    {
        IReadOnlyList<RetroCore.Abstractions.Machines.MachineOptionDescriptor> options =
            RetroCore.Abstractions.Machines.MachineOptionParser.GetOptions(typeof(Rv64Virt));
        RetroCore.Abstractions.Machines.MachineOptionDescriptor? jit = null;
        for (int i = 0; i < options.Count; i++)
        {
            if (options[i].Name == RiscVVirt.JitOption) jit = options[i];
        }
        Assert.That(jit, Is.Not.Null, "machine.info and the configuration window list it");
        Assert.That(jit!.Kind, Is.EqualTo(RetroCore.Abstractions.Machines.MachineOptionKind.Bool));
        Assert.That(jit.Default, Is.EqualTo("false"));
    }

    [Test]
    public void Entropy_Option_SameNumber_GivesTheSameDeviceTree_AndHostDoesNot()
    {
        Rv64Virt first = new Rv64Virt(RiscV32BareMachine.Extensions);
        Rv64Virt second = new Rv64Virt(RiscV32BareMachine.Extensions);
        Assert.That(first.DeviceTree.SequenceEqual(second.DeviceTree), Is.False, "by default each tree has its own rng-seed from the host");

        first.ConfigureFromArgs(new[] { "--entropy=12345" });
        second.ConfigureFromArgs(new[] { "--entropy=12345" });
        Assert.That(first.DeviceTree.SequenceEqual(second.DeviceTree), Is.True, "the same number, the same rng-seed");
        byte[] fixedTree = first.DeviceTree.ToArray();

        second.ConfigureFromArgs(new[] { "--entropy=12346" });
        Assert.That(second.DeviceTree.SequenceEqual(fixedTree), Is.False, "another number, another rng-seed");

        // Building the tree again (new boot arguments do) draws the same seed from the same number.
        first.SetBootArguments("", 0, 0);
        Assert.That(first.DeviceTree.SequenceEqual(fixedTree), Is.True);

        first.ConfigureFromArgs(new[] { "--entropy=host" });
        Assert.That(first.DeviceTree.SequenceEqual(fixedTree), Is.False, "back to the host's generator");
    }

    [TestCase("")]
    [TestCase("-1")]
    [TestCase("0x10")]
    [TestCase("18446744073709551616")]
    public void Entropy_Option_NotHostNorADecimalNumber_IsRefused(string value)
    {
        Rv64Virt machine = new Rv64Virt(RiscV32BareMachine.Extensions);
        Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--entropy=" + value }));
    }

    [Test]
    public void Entropy_Option_IsDeclaredForEveryRiscVMachine_AsHostByDefault()
    {
        IReadOnlyList<RetroCore.Abstractions.Machines.MachineOptionDescriptor> options =
            RetroCore.Abstractions.Machines.MachineOptionParser.GetOptions(typeof(Rv64Virt));
        RetroCore.Abstractions.Machines.MachineOptionDescriptor? entropy = null;
        for (int i = 0; i < options.Count; i++)
        {
            if (options[i].Name == RiscVVirt.EntropyOption) entropy = options[i];
        }
        Assert.That(entropy, Is.Not.Null, "machine.info and the configuration window list it");
        Assert.That(entropy!.Default, Is.EqualTo("host"));
    }

    // The bus carries 32-bit physical addresses: RAM from 2 GiB up stops at 4 GiB.
    [TestCase(0u)]
    [TestCase(RiscVVirt.MaxRamBytes + 1)]
    [TestCase(uint.MaxValue)]
    public void Ram_OfNothingOrPastTwoGiB_IsRefused(uint ramBytes)
    {
        ArgumentOutOfRangeException e = Assert.Throws<ArgumentOutOfRangeException>(() => new Rv64Virt(ramBytes));
        Assert.That(e.Message, Does.Contain("2 GiB"));
    }

    private static Rv64Virt TimerLoopMachine(int cyclesPerTick)
    {
        Rv64Virt machine = new Rv64Virt(RiscV32BareMachine.Extensions, cyclesPerTick);
        byte[] code = new byte[s_timerLoop.Length * 4];
        for (int i = 0; i < s_timerLoop.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(code.AsSpan(i * 4), s_timerLoop[i]);
        machine.LoadImage(code, RiscVVirt.RamBase, true);
        return machine;
    }

    // Priority 1 for the UART source, enabled in one context with threshold 0.
    private static void EnableUartInContext(RiscVVirt machine, int context)
    {
        Plic plic = machine.Plic;
        PlicWrite32(plic, RiscVVirt.PlicBase + 4u * RiscVVirt.UartIrq, 1);
        PlicWrite32(plic, RiscVVirt.PlicBase + 0x2000u + 0x80u * (uint)context, 1u << RiscVVirt.UartIrq);
        PlicWrite32(plic, RiscVVirt.PlicBase + 0x200000u + 0x1000u * (uint)context, 0);
    }

    private static void PlicWrite32(Plic plic, uint address, uint value)
    {
        for (int i = 0; i < 4; i++) plic.WriteByte(address + (uint)i, (byte)(value >> (8 * i)));
    }

    private static string RunCapturing(RiscVVirt machine, int instructions)
    {
        StringBuilder text = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);
        machine.Run(instructions);
        return text.ToString();
    }

    // The same machine at RV64, for the RV64 boot ROM and hello.
    private sealed class Rv64Virt : RiscVVirt
    {
        public Rv64Virt()
            : this(RiscV32BareMachine.Extensions)
        {
        }

        public Rv64Virt(IsaExtensions extensions)
            : base(Xlen.Rv64, extensions, 16u * 1024 * 1024)
        {
        }

        public Rv64Virt(IsaExtensions extensions, int cyclesPerTick)
            : base(Xlen.Rv64, extensions, 16u * 1024 * 1024, cyclesPerTick)
        {
        }

        public Rv64Virt(uint ramBytes)
            : base(Xlen.Rv64, RiscV32BareMachine.Extensions, ramBytes)
        {
        }
    }
}
