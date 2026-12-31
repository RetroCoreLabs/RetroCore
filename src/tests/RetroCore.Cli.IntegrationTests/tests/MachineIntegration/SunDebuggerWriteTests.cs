//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun4c;
using RetroCore.Machines.Sun4m;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// The ways into the memory of a SPARC machine from outside it, while the instruction it ran last is no store: the
/// debug protocol, the console's <c>mem.write</c>, and a host that puts a program on the bus.
/// </summary>
/// <remarks>
/// The memory of some of these machines asks the instruction for the size of a store. None of these writes has one.
/// </remarks>
[TestFixture]
[Category("CliIntegration")]
[NonParallelizable]
public sealed class SunDebuggerWriteTests
{
    private const uint Nop = 0x0100_0000u;
    private const uint Address = 0x2000;

    /// <summary>
    /// The bytes written are there, and the bytes around them stay.
    /// </summary>
    /// <param name="id">
    /// The machine.
    /// </param>
    /// <param name="way">
    /// Who writes.
    /// </param>
    [Test]
    public void AWriteFromOutside_StoresItsBytes_WhenTheLastInstructionIsNoStore(
        [Values("sun4m-ss5", "sun4m-ss4", "sun4m-lx", "sun4m-classic", "sun4m-ss10", "sun4m-ss20",
                "sun4c-ss1", "sun4c-ss1p", "sun4c", "sun4c-ipc", "sun4c-ipx", "sun4c-slc", "sun4c-elc")] string id,
        [Values("protocol", "console", "bus")] string way)
    {
        MachineBase machine = MachineOfNops(id);
        RecordingSink sink = new RecordingSink();
        using DapDebugSession debugger = new DapDebugSession();
        CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
        {
            OutputSink = sink,
            Prompter = new ScriptedPrompter(),
            Session = new MachineSession(_ => machine),
            ExtraServices = new object[] { debugger },
        });
        boot.Session.Attach(new MachineCatalogueEntry { Id = id });
        debugger.Attach(machine);
        machine.Run(4);
        CpuBase cpu = machine.Cpu!;

        switch (way)
        {
            case "protocol":
                DapResponse answer = debugger.SendRequest(new DapRequest
                {
                    Command = DapCommands.WriteMemory,
                    Arguments = new WriteMemoryRequest { MemoryReference = "0x2001", Data = Convert.ToBase64String(new byte[] { 0xAB, 0xCD }) },
                });
                Assert.That(answer.Success, Is.True, answer.Message);
                break;
            case "console":
                boot.Dispatcher.InvokeText("mem.write 0x2001 AB CD", boot.Context);
                Assert.That(sink.Errors, Is.Empty);
                break;
            default:
                // Main memory is space 0 on the physical bus of all of them.
                RetroCore.SystemBus.SystemBus bus = (RetroCore.SystemBus.SystemBus)machine.Bus;
                bus.WritePhysical(Address + 1, 0, 0xAB);
                bus.WritePhysical(Address + 2, 0, 0xCD);
                break;
        }

        byte[] there = new byte[4];
        for (int i = 0; i < there.Length; i++) there[i] = cpu.ReadByteForDebugger(Address + (uint)i);
        Assert.That(there, Is.EqualTo(new byte[] { 0, 0xAB, 0xCD, 0 }));
    }

    private static MachineBase MachineOfNops(string id)
    {
        byte[] prom = new byte[(id is "sun4m-ss4" or "sun4m-ss10" or "sun4m-ss20" ? 512 : 256) * 1024];
        for (int i = 0; i < prom.Length; i += 4) prom[i] = (byte)(Nop >> 24);
        switch (id)
        {
            case "sun4m-ss5": return new Sun4mSs5Machine(prom);
            case "sun4m-ss4": return new Sun4mSS4Machine(prom);
            case "sun4m-lx": return new Sun4mLxMachine(prom);
            case "sun4m-classic": return new Sun4mClassicMachine(prom);
            case "sun4m-ss10": return new Sun4mMachine("ss10", prom);
            case "sun4m-ss20": return new Sun4mMachine("ss20", prom);
        }

        string model = id switch { "sun4c" => "ss2", "sun4c-ss1p" => "ss1+", _ => id.Substring("sun4c-".Length) };
        Sun4cMachine machine = new Sun4cMachine(model, prom);
        // The MMU is always on: the page of the test is the memory at the same address, valid and writable.
        machine.MmuChip.WriteSegmap(Address, 5);
        machine.MmuChip.WritePte(Address, 0xC000_0000u | (Address >> 12));
        return machine;
    }
}
