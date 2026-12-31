//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.CPU.Intelx86;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting;
using RetroCore.Machines.AppleI;
using RetroCore.Machines.AppleII;
using RetroCore.Machines.AtariST;
using RetroCore.Machines.Base;
using RetroCore.Machines.BBCMicro;
using RetroCore.Machines.Dragon;
using RetroCore.Machines.PCAT;
using RetroCore.Machines.PCXT;
using RetroCore.Machines.RiscV;
using RetroCore.Machines.Tiki100;
using RetroCore.Machines.ZXSpectrum;
using RetroCore.Testing;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// A break point in a machine the engine runs in real time, as in the window: at the stop the engine goes on with its
/// pictures, and nothing in the machine moves.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EngineStopsTheWholeMachineTests
{
    // Far more than a stop takes, also on a busy computer.
    private const int StopTimeoutMs = 20_000;
    // Some 20 pictures of the engine.
    private const int StandMs = 400;
    private const uint Code = 0x4000;
    private const uint Data = 0x4100;

    private static readonly Dictionary<string, (Func<MachineBase> Make, AccessLoop Loop)> s_machines = new Dictionary<string, (Func<MachineBase>, AccessLoop)>
    {
        ["ZX Spectrum"] = (() => new ZXSpectrumMachine("128k"), AccessLoop.For8080(0x9000, 0x9100)),
        ["Dragon 32"] = (() => new Dragon32Machine(), AccessLoop.For6809(Code, Data)),
        ["Tiki-100"] = (() => new Tiki100Machine(), AccessLoop.For8080(0x9000, 0x9100)),
        ["BBC Micro"] = (() => Run(new BBCMicroMachine()), AccessLoop.For6502(0x2000, 0x2100)),
        ["Apple I"] = (() => new AppleIMachine(), AccessLoop.For6502(0x300, 0x400)),
        ["Apple II Plus"] = (() => new AppleIIPlusMachine(), AccessLoop.For6502(0x300, 0x2000)),
        ["Atari ST"] = (AtariSt, AccessLoop.For68000(Code, Data)),
        ["PC/XT"] = (PcXt, AccessLoop.For8086(0x5000, 0x6000)),
        ["PC/AT 386"] = (PcAt, AccessLoop.For80386(0x5000, 0x6000)),
        ["RISC-V"] = (() => new RiscV32BareMachine(), AccessLoop.ForRiscV(0x8000_4000, 0x8000_8100)),
    };

    private static IEnumerable<string> Names() => s_machines.Keys;

    /// <summary>
    /// Stops the machine at a store and at an instruction, each time with the engine's thread running on.
    /// </summary>
    /// <param name="name">
    /// The machine.
    /// </param>
    [TestCaseSource(nameof(Names))]
    public void WhileTheEngineRunsOn_NothingInTheMachineMoves(string name)
    {
        (Func<MachineBase> make, AccessLoop loop) = s_machines[name];
        MachineBase machine = make();
        byte[] code = loop.Bytes;
        for (int i = 0; i < code.Length; i++) machine.Cpu.WriteByteForDebugger(loop.Code + (uint)i, code[i]);
        Assert.That(machine.Cpu.TryGotoAddress(loop.Code, out string? error), Is.True, error);

        using DapDebugSession session = new DapDebugSession();
        using EmulationEngine engine = new EmulationEngine(session);
        engine.AttachMachine(machine);
        engine.Debug.EnableForPanel();
        using BlockingCollection<StoppedEventBody> stops = new BlockingCollection<StoppedEventBody>();
        using InProcessTransport transport = new InProcessTransport(session);
        using DapClient client = new DapClient(transport);
        client.Stopped += body => stops.Add(body);
        transport.Open();
        engine.SetAutoRun(true);
        engine.Start();

        client.SetDataBreakpoints(new DataBreakpoint { DataId = "0x" + loop.Accesses[0].Address.ToString("X"), AccessType = DapDataAccessType.Write });
        AssertStands(engine, machine, stops);
        client.SetDataBreakpoints();
        client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x" + loop.Code.ToString("X") });
        client.Continue();
        AssertStands(engine, machine, stops);
        client.SetInstructionBreakpoints();

        long before = Clocks(engine, machine);
        client.Continue();
        Assert.That(() => Clocks(engine, machine), Is.GreaterThan(before).After(StopTimeoutMs, 20), "goes on");
    }

    private static void AssertStands(EmulationEngine engine, MachineBase machine, BlockingCollection<StoppedEventBody> stops)
    {
        Assert.That(stops.TryTake(out _, StopTimeoutMs), Is.True, "no stop");
        // The engine's thread ends its slice, and makes the picture of it.
        System.Threading.Thread.Sleep(100);
        MachineState? before = null, after = null;
        engine.Invoke(() => before = MachineState.Of(machine));
        System.Threading.Thread.Sleep(StandMs);
        engine.Invoke(() => after = MachineState.Of(machine));
        Assert.That(after!.DifferencesFrom(before!), Is.Empty);
        Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
    }

    private static long Clocks(EmulationEngine engine, MachineBase machine)
    {
        long clocks = 0;
        engine.Invoke(() => clocks = machine.Cpu.TotalCycles);
        return clocks;
    }

    private static MachineBase Run(MachineBase machine)
    {
        machine.Run(1);    // the reset
        return machine;
    }

    private static MachineBase AtariSt()
    {
        AtariSTMachine machine = new AtariSTMachine("1040");
        machine.Cpu68000.State.SSP = 0x8000;
        return machine;
    }

    private static MachineBase PcXt()
    {
        PcXtMachine machine = new PcXtMachine();
        ref CpuState8086 s = ref ((Cpu8086)machine.Cpu).Registers.State;
        s.CS = 0;
        s.DS = 0;
        return machine;
    }

    private static MachineBase PcAt()
    {
        PcAt386Machine machine = new PcAt386Machine();
        machine.Reset();
        ref CpuState8086 s = ref machine.Cpu80x86.Registers.State;
        s.CS = 0;
        s.DS = 0;
        return machine;
    }
}
