//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;
using RetroCore.Machines.Dragon;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// End-to-end integration test exercising every built-in command module
/// against a real <see cref="Dragon32Machine"/> through the
/// <c>RetroCore.Cli.*</c> framework — all driven via
/// <c>Dispatcher.InvokeText</c>, no direct calls into the machine.
/// </summary>
/// <remarks>
/// Per-machine deeper tests (boot to BASIC prompt, ROM signatures, VDG
/// framebuffer canaries) live in the machine package's own test project
/// — see <c>src/Machines/DragonData/RetroCore.Machines.Dragon/tests/</c>.
/// This integration test only validates the framework wiring + that the
/// command surface reaches a running machine; the machine's own tests
/// validate the machine.
/// </remarks>
[TestFixture]
[Category("Dragon32")]
[Category("CliIntegration")]
public sealed class Dragon32IntegrationTests
{
    // Pin the Dragon32Machine type so its assembly is loaded by the time
    // CliIntegrationBootstrap.Create scans AppDomain.CurrentDomain.
    private static readonly Type _pin = typeof(Dragon32Machine);

    /// <summary>
    /// The tests here start a Dragon 32, which holds no ROM bytes of its own, and
    /// <c>machine.start</c> refuses to start it without its ROM file: fail them with the standard
    /// "ROM not installed" text when the file is not in the data folder.
    /// </summary>
    [OneTimeSetUp]
    public void RequireRoms()
    {
        RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
    }

    /// <summary>
    /// Constructs a fully wired test stack: bootstrap + DAP session
    /// (auto-attached on machine attach so debug commands work) +
    /// background / input / paste-queue / clipboard services so kb.* /
    /// bg.* / input.* light up via the bootstrap pre-registration path.
    /// </summary>
    private sealed class Harness : IDisposable
    {
        public CliBootstrapResult Boot { get; }
        public RecordingSink Sink { get; }
        public ScriptedPrompter Prompter { get; }
        public DapDebugSession Dap { get; }
        public PasteQueue PasteQueue { get; }
        public StubClipboard Clipboard { get; }
        public BackgroundVisibilityState BgState { get; }
        public InputModeState InputState { get; }

        public Harness()
        {
            Sink = new RecordingSink();
            Prompter = new ScriptedPrompter();
            Dap = new DapDebugSession();
            PasteQueue = new PasteQueue(framesBetweenBatches: 6);
            Clipboard = new StubClipboard();
            BgState = new BackgroundVisibilityState();
            InputState = new InputModeState();

            Boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = Sink,
                Prompter = Prompter,
                ExtraServices = new object[]
                {
                    Dap,            // exposes IDapRequestSink → DebugCommandModule
                    PasteQueue,     // → KeyboardCommandModule
                    Clipboard,      // → KeyboardCommandModule (IClipboardSource)
                    BgState,        // → BackgroundCommandModule
                    InputState,     // → InputCommandModule
                },
            });

            // The bootstrap fires HostChanged on attach but does NOT wire
            // the DAP session to the machine — that's the host's job.
            // Hook it here so debug commands route through the live
            // session as soon as machine.start fires.
            Boot.Session.OnAttached += (m, _) =>
            {
                if (m is MachineBase mb && !Dap.IsAttached) Dap.Attach(mb);
            };
            Boot.Session.OnDetached += (_, _) =>
            {
                if (Dap.IsAttached) Dap.Detach();
            };
        }

        public ICommandResult Dispatch(string line) => Boot.Dispatcher.InvokeText(line, Boot.Context);

        public Dragon32Machine StartDragon()
        {
            ICommandResult r = Dispatch("machine.start dragon32");
            Assert.That(r.Success, Is.True, "machine.start failed: " + string.Join(" | ", Sink.Errors));
            // Run a few instructions so the CPU has a non-reset PC for the
            // debug commands. Not strictly required (DAP commands work on a
            // halted CPU) but matches what a real user session looks like.
            ((Dragon32Machine)Boot.Session.Current!).Run(50);
            return (Dragon32Machine)Boot.Session.Current!;
        }

        public void Dispose()
        {
            if (Boot.Session.IsAttached) Dispatch("machine.stop");
            Dap.Dispose();
        }
    }

    private sealed class StubClipboard : IClipboardSource
    {
        private string _text = string.Empty;
        public bool HasText => _text.Length > 0;
        public string GetText() => _text;
        public void SetText(string text) { _text = text ?? string.Empty; }
    }

    // ─── Catalogue & lifecycle ────────────────────────────────────────────

    [Test]
    public void Catalogue_Discovers_Dragon32_From_LoadedAssembly()
    {
        using Harness h = new Harness();
        MachineCatalogueEntry? entry = h.Boot.Catalogue.FindById("dragon32");
        Assert.That(entry, Is.Not.Null);
        Assert.That(entry!.DisplayName, Is.EqualTo("Dragon 32"));
        Assert.That(entry.MachineTypeFullName, Does.Contain("Dragon32Machine"));
    }

    [Test]
    public void MachineList_Emits_Table()
    {
        using Harness h = new Harness();
        ICommandResult cr = h.Dispatch("machine.list");
        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.TableCount, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void MachineInfo_Returns_Detail()
    {
        using Harness h = new Harness();
        h.Sink.Clear();
        ICommandResult cr = h.Dispatch("machine.info dragon32");
        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        // machine.info writes lines; we don't pin exact text but at least
        // *something* must have been written.
        Assert.That(h.Sink.Lines.Count + h.Sink.TableCount, Is.GreaterThan(0));
    }

    [Test]
    public void MachineStart_Then_Current_Then_Pause_Run_Reset_Stop()
    {
        using Harness h = new Harness();
        Assert.That(h.Dispatch("machine.start dragon32").Success, Is.True);
        Assert.That(h.Boot.Session.Current, Is.InstanceOf<Dragon32Machine>());

        Assert.That(h.Dispatch("machine.current").Success, Is.True);
        Assert.That(h.Dispatch("machine.pause").Success, Is.True);
        Assert.That(h.Dispatch("machine.run").Success, Is.True);
        Assert.That(h.Dispatch("machine.reset").Success, Is.True);

        Assert.That(h.Dispatch("machine.stop").Success, Is.True);
        Assert.That(h.Boot.Session.IsAttached, Is.False);
    }

    [Test]
    public void MachineSlots_Lists_Dragons_Storage_Surface()
    {
        // Dragon32 declares cartridge / cassette / disk media directories
        // via [MediaDirectory]. machine.slots should at least dispatch
        // cleanly — exact slot names are a machine-package concern.
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();
        ICommandResult cr = h.Dispatch("machine.slots");
        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    // ─── Run / step actually advance the CPU ──────────────────────────────

    [Test]
    public void Direct_Run_Advances_PC_Through_BasicRom()
    {
        using Harness h = new Harness();
        h.StartDragon();
        Dragon32Machine m = (Dragon32Machine)h.Boot.Session.Current!;

        ushort pcBefore = (ushort)m.Cpu6809.Registers.PC;
        long executed = m.Run(maxInstructions: 100);
        ushort pcAfter = (ushort)m.Cpu6809.Registers.PC;

        Assert.That(executed, Is.GreaterThan(0L));
        Assert.That(pcAfter, Is.Not.EqualTo(pcBefore),
            "PC must change after running real ROM code");
    }

    // ─── Debug — registers ────────────────────────────────────────────────

    [Test]
    public void Debug_CpuRegs_Returns_Register_Table()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("cpu.regs");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        Assert.That(h.Sink.TableCount, Is.EqualTo(1),
            "cpu.regs must render exactly one register table");
    }

    [Test]
    public void Debug_CpuPc_Reports_Program_Counter()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("cpu.pc");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        Assert.That(string.Join('\n', h.Sink.Lines), Does.Contain("PC ="),
            "cpu.pc output must include 'PC =' literal");
    }

    [Test]
    public void Debug_CpuReg_By_Name_Returns_Value()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("cpu.reg PC");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        Assert.That(string.Join('\n', h.Sink.Lines), Does.Contain("PC ="));
    }

    // ─── Debug — disassembly ──────────────────────────────────────────────

    [Test]
    public void Debug_Disasm_At_PC_Returns_Instruction_Table()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("cpu.disasm --count 5");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        Assert.That(h.Sink.TableCount, Is.EqualTo(1),
            "cpu.disasm renders one table of instructions");
    }

    [Test]
    public void Debug_Disasm_At_Specific_Address_Works()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        // 0x8000 is the BASIC ROM entry — Dragon's reset vector points
        // into this area, so disassembling here is meaningful regardless
        // of where the CPU currently sits.
        ICommandResult cr = h.Dispatch("cpu.disasm --addr 0x8000 --count 3");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        Assert.That(h.Sink.TableCount, Is.EqualTo(1));
    }

    // ─── Debug — memory ───────────────────────────────────────────────────

    [Test]
    public void Debug_MemRead_From_BasicRom_Returns_Bytes()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("mem.read 0x8000 --count 16");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        // mem.read line includes "bytes=N base64=..." wire format.
        string output = string.Join('\n', h.Sink.Lines);
        Assert.That(output, Does.Contain("bytes=16"));
        Assert.That(output, Does.Contain("base64="));
    }

    [Test]
    public void Debug_MemDump_Renders_Hex_Plus_ASCII()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("mem.dump 0x8000 --count 32");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        // mem.dump writes to lines (hex+ascii is plain text, not a table).
        Assert.That(h.Sink.Lines.Count, Is.GreaterThan(0),
            "mem.dump must emit at least one hex/ASCII line");
    }

    [Test]
    public void Debug_MemWrite_Then_Read_RoundTrips_RAM()
    {
        // Dragon RAM lives at 0x0000-0x7FFF. Pick a low address far from
        // anything BASIC reset will clobber on the next instruction.
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult w = h.Dispatch("mem.write 0x0400 DEADBEEF");
        Assert.That(w.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);

        // Verify directly through the bus — DAP readMemory base64 then
        // decode would also work, but the bus check is cheaper and proves
        // the write actually landed in RAM.
        Dragon32Machine m = (Dragon32Machine)h.Boot.Session.Current!;
        Assert.That(m.Bus.ReadMemory(0x0400), Is.EqualTo(0xDE));
        Assert.That(m.Bus.ReadMemory(0x0401), Is.EqualTo(0xAD));
        Assert.That(m.Bus.ReadMemory(0x0402), Is.EqualTo(0xBE));
        Assert.That(m.Bus.ReadMemory(0x0403), Is.EqualTo(0xEF));
    }

    // ─── Debug — breakpoints ──────────────────────────────────────────────

    [Test]
    public void Debug_BreakSet_BreakList_BreakClear_RoundTrip()
    {
        using Harness h = new Harness();
        h.StartDragon();

        h.Sink.Clear();
        Assert.That(h.Dispatch("break.set 0x8100").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);

        h.Sink.Clear();
        Assert.That(h.Dispatch("break.list").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        // break.list renders a table when any breakpoints exist.
        Assert.That(h.Sink.TableCount, Is.GreaterThanOrEqualTo(1));

        h.Sink.Clear();
        Assert.That(h.Dispatch("break.clear --addr 0x8100").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    [Test]
    public void Debug_BreakClear_All_Works()
    {
        using Harness h = new Harness();
        h.StartDragon();

        h.Dispatch("break.set 0x8100");
        h.Dispatch("break.set 0x8200");
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("break.clear");
        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    // ─── Debug — watchpoints ──────────────────────────────────────────────

    [Test]
    public void Debug_WatchSet_WatchList_WatchClear_RoundTrip()
    {
        using Harness h = new Harness();
        h.StartDragon();

        h.Sink.Clear();
        Assert.That(h.Dispatch("watch.set 0x0400 --mode write").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);

        h.Sink.Clear();
        Assert.That(h.Dispatch("watch.list").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);

        h.Sink.Clear();
        Assert.That(h.Dispatch("watch.clear").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    /// <summary>
    /// A second <c>watch.set</c> keeps the breakpoints that are there: a physical one, a range and a register.
    /// </summary>
    [Test]
    public void Debug_WatchSet_KeepsTheEarlierOnes()
    {
        using Harness h = new Harness();
        h.StartDragon();
        RetroCore.Debugger.Abstractions.IWatchpointManager watch = h.Dap;
        watch.AddPhysical(0x0400, RetroCore.Abstractions.Memory.MemoryAccessType.Write);
        watch.AddPhysicalRange(0x2000, 0x20FF, RetroCore.Abstractions.Memory.MemoryAccessType.Read);

        h.Dispatch("watch.set 0x0500 --mode write");
        h.Dispatch("watch.set 0x0600 --mode read");
        h.Dispatch("watch.set phys:0x0700 --mode write");

        DapResponse answer = h.Dap.SendRequest(new DapRequest { Command = DapCommands.ListDataBreakpoints, Arguments = new ListDataBreakpointsRequest() });
        List<Breakpoint> kept = ((ListDataBreakpointsResponseBody)answer.Body!).Breakpoints;
        string[] texts = new string[kept.Count];
        for (int i = 0; i < texts.Length; i++) texts[i] = kept[i].InstructionReference + " " + kept[i].Message;
        Assert.That(texts, Is.EqualTo(new[] { "0x400 Write physical", "0x2000..0x20FF Read physical", "0x500 Write virtual", "0x600 Read virtual", "0x700 Write physical" }));
    }

    // ─── Debug — eval / modules / sources ─────────────────────────────────

    [Test]
    public void Debug_Eval_Returns_Register_Value()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("eval PC");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    [Test]
    public void Debug_Modules_Lists_Hardware()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("modules");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    // ─── Debug — radix / hex / dec / oct ─────────────────────────────────

    [Test]
    public void Debug_Radix_Switches_Number_Format()
    {
        using Harness h = new Harness();
        h.StartDragon();

        Assert.That(h.Dispatch("radix").Success, Is.True);
        Assert.That(h.Dispatch("hex").Success, Is.True);
        Assert.That(h.Dispatch("dec").Success, Is.True);
        Assert.That(h.Dispatch("oct").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    // ─── Trace ────────────────────────────────────────────────────────────

    [Test]
    public void Debug_Trace_On_Off_Cycle()
    {
        using Harness h = new Harness();
        h.StartDragon();

        h.Sink.Clear();
        Assert.That(h.Dispatch("trace.on --ring 256").Success, Is.True);
        // Run a bit so the trace ring captures something.
        ((Dragon32Machine)h.Boot.Session.Current!).Run(20);
        Assert.That(h.Dispatch("trace --count 5").Success, Is.True);
        Assert.That(h.Dispatch("trace.off").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    // ─── Step / continue / pause through DAP ──────────────────────────────

    [Test]
    public void Debug_Step_Continue_Pause_Dispatch_Through_Dap()
    {
        // DAP step / continue / pause are state-machine signals — the
        // CPU loop is supposed to react to them on its own thread. In a
        // headless test the loop isn't running, so we don't assert PC
        // movement here (call machine.Run after step if you want that).
        // This test confirms the command path reaches the DAP session
        // and gets a Success response, which is the framework wiring
        // claim.
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        Assert.That(h.Dispatch("cpu.pause").Success, Is.True);
        Assert.That(h.Dispatch("cpu.step").Success, Is.True);
        Assert.That(h.Dispatch("cpu.next").Success, Is.True);
        Assert.That(h.Dispatch("cpu.continue").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty,
            "step/continue/pause must succeed; got: " + string.Join(" | ", h.Sink.Errors));
    }

    // ─── kb.* through dispatcher (now that bootstrap pre-registers) ──────

    [Test]
    public void Kb_Type_Dispatches_And_Reports_Char_Count()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("kb.type AB");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty,
            "kb.type emitted error: " + string.Join(" | ", h.Sink.Errors));
        Assert.That(string.Join('\n', h.Sink.Lines), Does.Contain("queued 2 char"));
    }

    [Test]
    public void Kb_Paste_Reads_From_Clipboard_And_Routes_To_Machine()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Clipboard.SetText("HI");
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("kb.paste");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        Assert.That(string.Join('\n', h.Sink.Lines), Does.Contain("queued 2 char"));
    }

    // ─── bg.* / input.* through dispatcher ────────────────────────────────

    [Test]
    public void Bg_On_Off_Toggle_Status_Mutate_And_Report_State()
    {
        using Harness h = new Harness();

        Assert.That(h.Dispatch("bg.off").Success, Is.True);
        Assert.That(h.BgState.Visible, Is.False);

        Assert.That(h.Dispatch("bg.toggle").Success, Is.True);
        Assert.That(h.BgState.Visible, Is.True);

        Assert.That(h.Dispatch("bg.status").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    [Test]
    public void Input_Mode_Switches_Between_Text_And_Matrix()
    {
        using Harness h = new Harness();

        Assert.That(h.Dispatch("input.mode matrix").Success, Is.True);
        Assert.That(h.InputState.TextInputEnabled, Is.False);

        Assert.That(h.Dispatch("input.mode text").Success, Is.True);
        Assert.That(h.InputState.TextInputEnabled, Is.True);

        Assert.That(h.Dispatch("input.status").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    // ─── Display ──────────────────────────────────────────────────────────

    [Test]
    public void Display_Status_Reports_Surface_State()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("display.status");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        // display.status emits a detail table.
        Assert.That(h.Sink.TableCount, Is.GreaterThanOrEqualTo(1));
    }

    // ─── Diagnostics ──────────────────────────────────────────────────────

    [Test]
    public void Diag_Modules_Lists_Active_Modules_As_Table()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("diag.modules");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        Assert.That(h.Sink.TableCount, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void Diag_Commands_Lists_Every_Command_As_Table()
    {
        using Harness h = new Harness();
        h.StartDragon();
        h.Sink.Clear();

        ICommandResult cr = h.Dispatch("diag.commands");

        Assert.That(cr.Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
        Assert.That(h.Sink.TableCount, Is.GreaterThanOrEqualTo(1));
    }

    // ─── Core (help / version) ────────────────────────────────────────────

    [Test]
    public void Core_Help_And_Version_Dispatch_Cleanly()
    {
        using Harness h = new Harness();

        Assert.That(h.Dispatch("help").Success, Is.True);
        Assert.That(h.Dispatch("version").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    // ─── Script ───────────────────────────────────────────────────────────

    [Test]
    public void Script_Set_And_Vars_RoundTrip()
    {
        using Harness h = new Harness();

        Assert.That(h.Dispatch("script.set FOO bar").Success, Is.True);
        Assert.That(h.Dispatch("script.vars").Success, Is.True);
        Assert.That(h.Dispatch("script.unset FOO").Success, Is.True);
        Assert.That(h.Sink.Errors, Is.Empty);
    }

    // ─── End-to-end canonical session ─────────────────────────────────────

    [Test]
    public void Full_Session_Drives_Every_Major_Subsystem_Through_Dispatcher()
    {
        // The "stress" flow: catalogue → start → run → registers →
        // disassemble → memory dump → memory write → breakpoint →
        // step → keyboard → display status → diagnostics → stop.
        // No errors anywhere.
        using Harness h = new Harness();

        Assert.That(h.Dispatch("machine.list").Success, Is.True);
        Assert.That(h.Dispatch("machine.info dragon32").Success, Is.True);
        Assert.That(h.Dispatch("machine.start dragon32").Success, Is.True);
        Assert.That(h.Dispatch("machine.current").Success, Is.True);

        Dragon32Machine m = (Dragon32Machine)h.Boot.Session.Current!;
        m.Run(50);

        Assert.That(h.Dispatch("cpu.regs").Success, Is.True);
        Assert.That(h.Dispatch("cpu.pc").Success, Is.True);
        Assert.That(h.Dispatch("cpu.disasm --count 3").Success, Is.True);
        Assert.That(h.Dispatch("mem.dump 0x8000 --count 16").Success, Is.True);
        Assert.That(h.Dispatch("mem.write 0x0400 ABCD").Success, Is.True);
        Assert.That(h.Dispatch("break.set 0x8100").Success, Is.True);
        Assert.That(h.Dispatch("break.list").Success, Is.True);
        Assert.That(h.Dispatch("break.clear").Success, Is.True);
        Assert.That(h.Dispatch("cpu.pause").Success, Is.True);
        Assert.That(h.Dispatch("cpu.step").Success, Is.True);
        Assert.That(h.Dispatch("kb.type \"PRINT\"").Success, Is.True);
        Assert.That(h.Dispatch("display.status").Success, Is.True);
        Assert.That(h.Dispatch("diag.modules").Success, Is.True);
        Assert.That(h.Dispatch("machine.stop").Success, Is.True);

        Assert.That(h.Sink.Errors, Is.Empty,
            "no command should emit an error on the canonical full-session flow; got: "
            + (h.Sink.Errors.Count == 0 ? "(none)" : string.Join(" | ", h.Sink.Errors)));
        Assert.That(h.Boot.Session.IsAttached, Is.False);
    }
}
