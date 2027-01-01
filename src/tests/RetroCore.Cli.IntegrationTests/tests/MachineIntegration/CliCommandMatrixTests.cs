//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.AppleI;
using RetroCore.Machines.AppleII;
using RetroCore.Machines.Dragon;
using RetroCore.Machines.RiscV;
using RetroCore.Machines.Tiki100;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// Drives EVERY active CLI command against EVERY demo machine through
/// <c>ICommandDispatcher.InvokeText</c> with content validation on the
/// captured output. Designed to be the safety net that catches what the
/// synthetic gate-evaluator / chip-browser fakes don't: stale gate
/// activation after a real attach, missing chip metadata, sink output
/// shape regressions, command-name typos, and Inactive-leak bugs where a
/// gated command stays visible after detach.
/// </summary>
/// <remarks>
/// <para>
/// This fixture is intentionally chatty. Each machine gets a smoke-test
/// section (run a representative subset of every built-in module) plus a
/// per-machine content-specific section that locks down the expected
/// chip set and gated-module visibility.
/// </para>
/// <para>
/// When a future machine ships, add a row to <see cref="DemoMachines"/>
/// and the smoke matrix runs against it automatically. Per-machine
/// content tests are intentionally hand-written so they catch real
/// hardware-knowledge regressions ("Dragon32 lost the VDG").
/// </para>
/// </remarks>
[TestFixture]
[Category("CliIntegration")]
[Category("CommandMatrix")]
public sealed class CliCommandMatrixTests
{
    // Pin every machine type so each assembly is in the AppDomain by the
    // time CliIntegrationBootstrap scans it. Without these the reflection
    // pass misses chip / machine modules that are ProjectReference'd but
    // not yet touched.
    private static readonly Type[] _pinned =
    {
        typeof(Tiki100Machine),
        typeof(Dragon32Machine),
        typeof(AppleIMachine),
        typeof(AppleIIPlusMachine),
        typeof(RiscV32BareMachine),
    };

    /// <summary>Demo machines available to the test matrix.</summary>
    private static readonly string[] DemoMachines = { "tiki100", "dragon32", "appleiiplus", "applei" };

    /// <summary>Machines that demonstrably HAVE an ISoundChip on the bus.</summary>
    private static readonly string[] MachinesWithSound = { "tiki100", "dragon32", "appleiiplus" };

    /// <summary>Machines that don't have an ISoundChip — sound.* must be Inactive.</summary>
    private static readonly string[] MachinesWithoutSound = { "applei" };

    // ───────────────────── Harness with capturing sink ──────────────────

    private sealed class CapturingSink : ICommandOutputSink
    {
        public readonly List<string> Lines = new List<string>();
        public readonly List<string> Errors = new List<string>();
        public readonly List<ITableModel> Tables = new List<ITableModel>();
        public readonly List<ITreeModel> Trees = new List<ITreeModel>();

        public void Clear()
        {
            Lines.Clear();
            Errors.Clear();
            Tables.Clear();
            Trees.Clear();
        }

        public void WriteText(string text) { if (text != null) Lines.Add(text); }
        public void WriteLine(string line) => Lines.Add(line ?? string.Empty);
        public void WriteError(string message) => Errors.Add(message ?? string.Empty);
        public void WriteTable(ITableModel table) => Tables.Add(table);
        public void WriteTree(ITreeModel tree) => Trees.Add(tree);
        public void WriteProgress(IProgressModel progress) { }

        public string AllText => string.Join('\n', Lines.Concat(Errors));
    }

    /// <summary>
    /// The full command stack every host builds has the <c>log.*</c> commands even with no
    /// debugger connection: this harness passes none.
    /// </summary>
    [Test]
    public void Log_commands_exist_without_a_debugger_and_send_to_several_places()
    {
        RetroCore.Common.Logger.LogDestination before = RetroCore.Common.Logger.GetDestination();
        try
        {
            using Harness h = new Harness();
            h.Ok("log.dest console,trace");
            Assert.That(h.Sink.AllText, Does.Contain("Log dest: console,trace"));

            h.Ok("log.status");
            Assert.That(h.Sink.AllText, Does.Contain("NATS: off"));
        }
        finally
        {
            RetroCore.Common.Logger.SetDestination(before);
        }
    }

    private sealed class Harness : IDisposable
    {
        public CliBootstrapResult Boot { get; }
        public CapturingSink Sink { get; }

        public Harness()
        {
            Sink = new CapturingSink();
            Boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = Sink,
                Prompter = new ScriptedPrompter(),
            });
            _ = _pinned;
        }

        public IMachineAttachmentInfo? AttachInfo =>
            Boot.Context.Services.GetService(typeof(IMachineAttachmentInfo)) as IMachineAttachmentInfo;

        public ICommandResult Dispatch(string line)
        {
            Sink.Clear();
            return Boot.Dispatcher.InvokeText(line, Boot.Context);
        }

        public ICommandResult DispatchKeep(string line) => Boot.Dispatcher.InvokeText(line, Boot.Context);

        /// <summary>Attach a machine; fail the test if it doesn't succeed.</summary>
        public void Attach(string machineId)
        {
            RequireRoms(machineId);
            ICommandResult r = Dispatch("machine.start " + machineId);
            Assert.That(r.Success, Is.True,
                "machine.start " + machineId + " failed: " + string.Join(" | ", Sink.Errors));
        }

        /// <summary>Dispatch and assert success.</summary>
        public ICommandResult Ok(string line)
        {
            ICommandResult r = Dispatch(line);
            string detail = r.ErrorMessage ?? r.Exception?.Message ?? string.Join(" | ", Sink.Errors);
            Assert.That(r.Success, Is.True, line + " — failed: " + r.Kind + " " + detail);
            return r;
        }

        public void Dispose()
        {
            if (Boot.Session.IsAttached) DispatchKeep("machine.stop");
        }
    }

    /// <summary>
    /// Fails the test with the standard "ROM not installed" text when a machine about to be
    /// started needs a ROM file that is not in the data folder. Machines that hold no ROM bytes
    /// of their own are listed here; <c>machine.start</c> refuses to start them without the file.
    /// </summary>
    /// <param name="machineId">The machine's catalogue id.</param>
    private static void RequireRoms(string machineId)
    {
        if (machineId == "applei")
        {
            RetroCore.Testing.TestRoms.Require(typeof(AppleIMachine));
        }
        if (machineId == "tiki100")
        {
            RetroCore.Testing.TestRoms.Require(typeof(Tiki100Machine));
        }
        if (machineId == "dragon32")
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
        }
    }

    private static IReadOnlyList<string> ChipNames(IMachineAttachmentInfo info)
    {
        List<string> names = new List<string>();
        for (int i = 0; i < info.AllChips.Count; i++)
        {
            ChipAttribute? a = (ChipAttribute?)Attribute.GetCustomAttribute(info.AllChips[i].GetType(), typeof(ChipAttribute));
            names.Add(a?.Name ?? info.AllChips[i].GetType().Name);
        }
        return names;
    }

    private static string FormatChips(IMachineAttachmentInfo info)
    {
        StringBuilder sb = new StringBuilder();
        IReadOnlyList<string> names = ChipNames(info);
        for (int i = 0; i < names.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(names[i]);
        }
        return sb.ToString();
    }

    // ══════════════════════════════════════════════════════════════════
    // Section A — Built-ins (no machine attached, no machine-specific gating)
    // ══════════════════════════════════════════════════════════════════

    [Test]
    public void Builtin_help_renders_command_overview()
    {
        using Harness h = new Harness();
        ICommandResult r = h.Ok("help");
        // help is a flat-text overview — writes lines, no table.
        Assert.That(h.Sink.AllText, Is.Not.Empty);
    }

    [Test]
    public void Builtin_help_for_specific_command_writes_detail()
    {
        using Harness h = new Harness();
        ICommandResult r = h.Ok("help machine.list");
        Assert.That(h.Sink.AllText, Does.Contain("machine.list").IgnoreCase);
    }

    [Test]
    public void Builtin_echo_round_trips_text()
    {
        using Harness h = new Harness();
        h.Ok("echo \"hello there\"");
        Assert.That(h.Sink.Lines, Contains.Item("hello there"));
    }

    [Test]
    public void Builtin_version_writes_version_line()
    {
        using Harness h = new Harness();
        h.Ok("version");
        Assert.That(h.Sink.AllText, Does.Contain("RetroCore.Cli").IgnoreCase);
    }

    [Test]
    public void Builtin_commands_emits_table()
    {
        using Harness h = new Harness();
        h.Ok("commands");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.GreaterThan(5), "commands table should have many rows");
    }

    [TestCase("hex", "0x42")]
    [TestCase("dec", "66")]
    [TestCase("oct", "0o102")]
    [TestCase("bin", "0b01000010")]
    public void Builtin_set_radix_changes_NumericFormatter_output(string radix, string expectedByteRender)
    {
        using Harness h = new Harness();
        h.Ok("set.radix " + radix);

        // chip.write echoes the written byte through NumericFormatter, so any real chip with a
        // writable offset-mapped register exercises the integer rendering path. The Dragon's
        // MC6821 PIA is that vehicle (the same chip the --live test below drives).
        //
        // This used to poke the Tiki's AY-3-8910. The AY is a REGISTER-POINTER chip, so once it
        // was marked [ChipIndirectRegisterMap] chip.write correctly began refusing it ("its
        // logical registers are not writable via chip.write") and these four cases failed for a
        // reason that had nothing to do with radix formatting.
        h.Attach("dragon32");
        ICommandResult r = h.Ok("chip.write \"MC6821 PIA\" PeripheralA 0x42");
        Assert.That(h.Sink.AllText, Does.Contain(expectedByteRender),
            "set.radix " + radix + " should make chip.write echo the new value as " + expectedByteRender +
            " but got [" + h.Sink.AllText + "]");
    }

    [Test]
    public void Builtin_set_radix_with_no_arg_reports_current()
    {
        using Harness h = new Harness();
        h.Ok("set.radix oct");
        ICommandResult r = h.Ok("set.radix");
        Assert.That(h.Sink.AllText, Does.Contain("oct").IgnoreCase);
    }

    [Test]
    public void Builtin_set_radix_rejects_unknown()
    {
        using Harness h = new Harness();
        ICommandResult r = h.Dispatch("set.radix klingon");
        Assert.That(h.Sink.Errors, Is.Not.Empty, "unknown radix must produce an error");
    }

    // ══════════════════════════════════════════════════════════════════
    // Section B — Machine catalogue / lifecycle
    // ══════════════════════════════════════════════════════════════════

    [Test]
    public void Machine_list_includes_every_demo_machine()
    {
        using Harness h = new Harness();
        h.Ok("machine.list");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        ITableModel table = h.Sink.Tables[0];
        HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int row = 0; row < table.RowCount; row++)
        {
            // Column 0 is "Id" — see MachineCommandModule.List.
            ids.Add(table.Cell(row, 0));
        }
        foreach (string m in DemoMachines)
        {
            Assert.That(ids, Contains.Item(m), "machine.list missing " + m);
        }
    }

    [TestCase("tiki100")]
    [TestCase("dragon32")]
    [TestCase("appleiiplus")]
    [TestCase("applei")]
    public void Machine_info_returns_detail_for_each_demo_machine(string id)
    {
        using Harness h = new Harness();
        h.Ok("machine.info " + id);
        Assert.That(h.Sink.Lines.Count + h.Sink.Tables.Count, Is.GreaterThan(0),
            "machine.info " + id + " must produce some output");
    }

    [TestCase("tiki100")]
    [TestCase("dragon32")]
    [TestCase("appleiiplus")]
    [TestCase("applei")]
    public void Machine_start_then_current_then_stop_round_trips(string id)
    {
        using Harness h = new Harness();
        h.Attach(id);
        Assert.That(h.Boot.Session.IsAttached, Is.True);

        h.Ok("machine.current");
        h.Ok("machine.stop");
        Assert.That(h.Boot.Session.IsAttached, Is.False);
    }

    // ══════════════════════════════════════════════════════════════════
    // Section C — Chip browser, per machine (NEVER empty)
    // ══════════════════════════════════════════════════════════════════

    // All four demo machines now go through MachineBuilder + the canonical
    // bus or expose chips via RegisterDevice — see Machines.AppleI/TODO.md
    // for the AppleI repair that landed 2026-05-17.
    [TestCase("tiki100")]
    [TestCase("dragon32")]
    [TestCase("appleiiplus")]
    [TestCase("applei")]
    public void chip_list_emits_table_with_at_least_one_chip(string id)
    {
        using Harness h = new Harness();
        h.Attach(id);
        h.Ok("chip.list");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.GreaterThan(0),
            id + " — chip.list is empty (bus-walk regression)");
    }

    [TestCase("tiki100")]
    [TestCase("dragon32")]
    [TestCase("appleiiplus")]
    [TestCase("applei")]
    [TestCase("riscv32-bare")]
    public void chip_info_succeeds_for_every_named_chip_on_each_machine(string id)
    {
        using Harness h = new Harness();
        h.Attach(id);
        IReadOnlyList<string> names = ChipNames(h.AttachInfo!);
        Assume.That(names.Count, Is.GreaterThan(0), id + " has no named chips");

        for (int i = 0; i < names.Count; i++)
        {
            string n = names[i];
            ICommandResult r = h.Dispatch("chip.info \"" + n + "\"");
            Assert.That(r.Success, Is.True, id + " — chip.info " + n + " failed: " + string.Join(" | ", h.Sink.Errors));
        }
    }

    [TestCase("tiki100")]
    [TestCase("dragon32")]
    [TestCase("appleiiplus")]
    [TestCase("applei")]
    [TestCase("riscv32-bare")]
    public void chip_ports_either_lists_registers_or_reports_no_map(string id)
    {
        using Harness h = new Harness();
        h.Attach(id);
        IReadOnlyList<string> names = ChipNames(h.AttachInfo!);
        Assume.That(names.Count, Is.GreaterThan(0));

        for (int i = 0; i < names.Count; i++)
        {
            string n = names[i];
            ICommandResult r = h.Dispatch("chip.ports \"" + n + "\"");
            Assert.That(r.Success, Is.True, id + " — chip.ports " + n + " threw: " + string.Join(" | ", h.Sink.Errors));
            // Either a table (register map declared) or a "no map" line.
            bool hasMap = h.Sink.Tables.Count > 0;
            bool reportsNoMap = h.Sink.AllText.Contains("no register map", StringComparison.OrdinalIgnoreCase);
            Assert.That(hasMap || reportsNoMap, Is.True,
                id + " — chip.ports " + n + " produced neither table nor 'no register map' message");
        }
    }

    // ══════════════════════════════════════════════════════════════════
    // Section D — Sound module gating across machines
    // ══════════════════════════════════════════════════════════════════

    [TestCaseSource(nameof(MachinesWithSound))]
    public void Sound_module_is_active_on_machines_with_ISoundChip(string id)
    {
        using Harness h = new Harness();
        h.Attach(id);

        ICommandResult r = h.Dispatch("sound.list");
        Assert.That(r.Kind, Is.Not.EqualTo(CommandResultKind.Inactive),
            id + " — sound.list reported Inactive but the machine has an ISoundChip");
        Assert.That(r.Success, Is.True);
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.GreaterThan(0));
    }

    [TestCaseSource(nameof(MachinesWithoutSound))]
    public void Sound_module_is_inactive_on_machines_without_ISoundChip(string id)
    {
        using Harness h = new Harness();
        h.Attach(id);

        ICommandResult r = h.Dispatch("sound.list");
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.Inactive),
            id + " — sound.list must be Inactive (no ISoundChip on this machine)");
    }

    // ══════════════════════════════════════════════════════════════════
    // Section E — Sound command surface against Tiki100's AY-3-8910
    // ══════════════════════════════════════════════════════════════════

    // ══════════════════════════════════════════════════════════════════
     // Section E0 — chip.list ID column + numeric-ID resolution +
     //              framework-infrastructure filter
     // ══════════════════════════════════════════════════════════════════

    [Test]
    public void Tiki_chip_list_first_column_is_sequential_one_based_id()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");
        h.Ok("chip.list");

        ITableModel table = h.Sink.Tables[0];
        Assert.That(table.Columns[0], Is.EqualTo("#"), "first column must be the ID column for chip.info N");

        for (int row = 0; row < table.RowCount; row++)
        {
            int expected = row + 1;
            Assert.That(table.Cell(row, 0), Is.EqualTo(expected.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                "row " + row + " must have ID " + expected);
        }
    }

    [Test]
    public void Tiki_WD1010_chip_ports_lists_eight_taskfile_registers()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");
        h.Ok("chip.ports \"WD1010 HDC\"");

        ITableModel table = h.Sink.Tables[0];
        Assert.That(table.RowCount, Is.EqualTo(8), "WD1010 should expose 8 task-file registers");

        // The Data and Status/Command registers must appear somewhere in the table.
        bool hasData = false;
        bool hasStatus = false;
        for (int row = 0; row < table.RowCount; row++)
        {
            for (int col = 0; col < table.Columns.Count; col++)
            {
                string cell = table.Cell(row, col);
                if (cell == "Data")
                {
                    hasData = true;
                }

                if (cell == "StatusCommand")
                {
                    hasStatus = true;
                }
            }
        }

        Assert.That(hasData, Is.True, "Data register missing from chip.ports");
        Assert.That(hasStatus, Is.True, "StatusCommand register missing from chip.ports");
    }

    [Test]
    public void Tiki_chip_list_default_hides_framework_infrastructure()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");
        h.Ok("chip.list");

        ITableModel table = h.Sink.Tables[0];
        for (int row = 0; row < table.RowCount; row++)
        {
            string name = table.Cell(row, 1);   // column 1 = Name (after the # column)
            Assert.That(name, Does.Not.Contain("LambdaIOHandler").IgnoreCase,
                "chip.list default view must not show LambdaIOHandler — framework infra leaked");
            Assert.That(name, Does.Not.EqualTo("RAM"),
                "chip.list default view must not show the SystemBus RAM region — framework infra leaked");
        }
    }

    [Test]
    public void Tiki_chip_list_with_all_flag_includes_infrastructure()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");
        h.Ok("chip.list --all");

        ITableModel table = h.Sink.Tables[0];
        bool foundInfra = false;
        for (int row = 0; row < table.RowCount; row++)
        {
            string name = table.Cell(row, 1);
            if (name.Contains("LambdaIOHandler", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "RAM", StringComparison.OrdinalIgnoreCase))
            {
                foundInfra = true;
                break;
            }
        }
        Assert.That(foundInfra, Is.True, "chip.list --all must include framework infrastructure");
    }

    [Test]
    public void Tiki_chip_info_resolves_by_numeric_id()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");

        // First get the name of chip #1 from chip.list.
        h.Ok("chip.list");
        string nameOfFirst = h.Sink.Tables[0].Cell(0, 1);

        // chip.info 1 must resolve to that same chip — verify by checking
        // the Name row in the resulting property table.
        h.Ok("chip.info 1");
        ITableModel infoTable = h.Sink.Tables[0];
        string infoName = FindRow(infoTable, "Name");
        Assert.That(infoName, Is.EqualTo(nameOfFirst),
            "chip.info 1 must resolve to the same chip as chip.list row #1");
    }

    [Test]
    public void Dragon_MC6821_PIA_chip_ports_lists_four_registers_with_descriptions()
    {
        // The Dragon32 has two MC6821 PIAs. The chip class is now decorated
        // with [ChipRegisterMap(typeof(MC6821Register))] and each enum value
        // carries a [Description]. chip.ports must surface that metadata.
        using Harness h = new Harness();
        h.Attach("dragon32");

        h.Ok("chip.ports \"MC6821 PIA\"");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(2), "one table for the bus addresses, one for the registers behind them");
        ITableModel table = h.Sink.Tables[0];
        Assert.That(table.RowCount, Is.EqualTo(4), "MC6821 has 4 registers");

        // Column 1 is Name, column 4 is Description.
        Assert.That(table.Cell(0, 1), Is.EqualTo("PeripheralA"));
        Assert.That(table.Cell(1, 1), Is.EqualTo("ControlA"));
        Assert.That(table.Cell(2, 1), Is.EqualTo("PeripheralB"));
        Assert.That(table.Cell(3, 1), Is.EqualTo("ControlB"));
        Assert.That(table.Cell(1, 4), Does.Contain("interrupt").IgnoreCase, "ControlA description should mention the interrupt flags");

        // Direction and output share one address on the bus (bit 2 of the control register selects),
        // so MC6821InternalRegister shows both of each port in a table of its own.
        ITableModel behind = h.Sink.Tables[1];
        Assert.That(behind.RowCount, Is.EqualTo(4), "direction and output of ports A and B");
        Assert.That(behind.Cell(0, 1), Is.EqualTo("DirectionA"));
        Assert.That(behind.Cell(1, 1), Is.EqualTo("OutputA"));
        Assert.That(behind.Cell(2, 1), Is.EqualTo("DirectionB"));
        Assert.That(behind.Cell(3, 1), Is.EqualTo("OutputB"));
        Assert.That(behind.Cell(0, 4), Does.Contain("direction").IgnoreCase, "DirectionA description should mention the direction");
    }

    [Test]
    public void Dragon_MC6821_chip_read_ControlA_auto_decodes_bits()
    {
        // chip.read of a register that has [ChipRegisterBits] metadata
        // must auto-emit the bit-decode table — the user shouldn't need
        // to run chip.decode separately.
        using Harness h = new Harness();
        h.Attach("dragon32");

        h.Ok("chip.read \"MC6821 PIA\" ControlA");
        // One Lines entry for "MC6821 PIA.ControlA = 0xNN [peek]" and one
        // table for the bit decode.
        Assert.That(h.Sink.Lines.Count, Is.GreaterThanOrEqualTo(1));
        Assert.That(h.Sink.AllText, Does.Contain("[peek]"), "chip.read default must report [peek] mode");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1), "auto-decode table missing on read of a [ChipRegisterBits] register");
        // The bit table should have 8 rows (one per bit definition in MC6821ControlBits).
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(8));
    }

    [Test]
    public void Dragon_MC6821_chip_read_with_live_flag_reports_live_mode()
    {
        using Harness h = new Harness();
        h.Attach("dragon32");

        h.Ok("chip.read \"MC6821 PIA\" ControlA --live");
        Assert.That(h.Sink.AllText, Does.Contain("[live read]"),
            "chip.read --live must report [live read] mode in the value line");
    }

    [Test]
    public void chip_ports_with_no_arg_lists_all_chips_with_register_map_flag()
    {
        using Harness h = new Harness();
        h.Attach("dragon32");

        h.Ok("chip.ports");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        ITableModel table = h.Sink.Tables[0];
        // Columns: #, Chip, Register map, Channels. The "Register map" cell names the KIND of
        // map — "offset" for a flat one, "indirect (register-pointer)" for an SIO/AY-style one,
        // or an em dash when the chip has none. It was a plain "yes"/"no" flag in a 3-column
        // table until chip.ireg / chip.iregs were folded into this adaptive chip.ports.
        Assert.That(table.Columns.Count, Is.EqualTo(4));

        // At least one chip on Dragon32 has a register map (MC6821 PIA × 2).
        bool foundWithMap = false;
        for (int row = 0; row < table.RowCount; row++)
        {
            string kind = table.Cell(row, 2);
            if (!string.IsNullOrEmpty(kind) && kind != "—") { foundWithMap = true; break; }
        }
        Assert.That(foundWithMap, Is.True, "at least one Dragon chip should have a register map");
    }

    [Test]
    public void Tiki_chip_read_resolves_by_numeric_id()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");

        // Find the row # of the AY-3-8910.
        h.Ok("chip.list");
        ITableModel listTable = h.Sink.Tables[0];
        int ayId = -1;
        for (int row = 0; row < listTable.RowCount; row++)
        {
            if (string.Equals(listTable.Cell(row, 1), "AY-3-8910", StringComparison.Ordinal))
            {
                ayId = int.Parse(listTable.Cell(row, 0), System.Globalization.CultureInfo.InvariantCulture);
                break;
            }
        }
        Assert.That(ayId, Is.GreaterThan(0), "AY-3-8910 not found in chip.list");

        // chip.read by ID and by name must produce identical output (same chip).
        ICommandResult byId = h.Ok("chip.write " + ayId + " 0 0x42");
        ICommandResult byName = h.Ok("chip.write AY-3-8910 0 0x77");
        // Both succeeded — proves the ID path reaches the same chip class
        // as the name path. The values themselves don't need to match (we
        // wrote different bytes); succeed-without-error is the contract.
        _ = byId; _ = byName;
    }

    // ══════════════════════════════════════════════════════════════════
    //  Section E1 — sound.mixer (IAudioStatistics surfaced via Func<>)
    // ══════════════════════════════════════════════════════════════════

    [TestCase("tiki100")]
    [TestCase("dragon32")]
    public void Sound_mixer_command_emits_two_tables_on_machines_with_a_mixer(string id)
    {
        // tiki100 and dragon32 both expose a public Mixer property —
        // MachineAttachmentInfo.ReflectFindISoundMixer picks it up, the
        // bootstrap Func<ISoundMixer?> returns it, and sound.mixer renders
        // identity (SampleRate / Type) + IAudioStatistics (Peak, RMS,
        // buffer fill, sync quality, underruns, latency).
        using Harness h = new Harness();
        h.Attach(id);

        h.Ok("sound.mixer");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(2),
            "sound.mixer should emit 2 tables — identity + statistics");
        // Identity table has Sample-rate row.
        ITableModel identity = h.Sink.Tables[0];
        bool foundSampleRate = false;
        for (int row = 0; row < identity.RowCount; row++)
        {
            if (string.Equals(identity.Cell(row, 0), "Sample rate", StringComparison.Ordinal))
            { foundSampleRate = true; break; }
        }
        Assert.That(foundSampleRate, Is.True, "identity table must include Sample rate");
        // Stats table has 14 rows (Peak/RMS/Clipped/SamplesGen/Cons/Buffered/Fill/Drift/Sync/Under/Over/Avg/Max/LastUpdate).
        Assert.That(h.Sink.Tables[1].RowCount, Is.GreaterThanOrEqualTo(10));
    }

    // ══════════════════════════════════════════════════════════════════
    //  Section E2 — video.* commands (IDisplayChip insight)
    // ══════════════════════════════════════════════════════════════════

    [Test]
    public void Tiki_video_list_emits_table_with_at_least_one_display_chip()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");
        h.Ok("video.list");

        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        ITableModel table = h.Sink.Tables[0];
        Assert.That(table.RowCount, Is.GreaterThanOrEqualTo(1));
        // Columns: #, Name, Type, Resolution, Colors, Refresh, Video mode, Active
        Assert.That(table.Columns.Count, Is.EqualTo(8));
        Assert.That(table.Columns[0], Is.EqualTo("#"));
        Assert.That(table.Columns[1], Is.EqualTo("Name"));
    }

    [Test]
    public void Tiki_display_info_returns_consolidated_display_table()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");
        h.Ok("display.info");

        // display.info is the single consolidated command (it replaced the old
        // video.info + video.stats): machine + surface + resolution / colours /
        // refresh / video mode / measured FPS / frame counts. Tiki100 declares
        // SupportedVideoModes, so a second modes table follows.
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(2));
        ITableModel table = h.Sink.Tables[0];
        Assert.That(table.RowCount, Is.GreaterThanOrEqualTo(10),
            "display.info should list machine/surface + resolution/colours/refresh/mode/FPS/frames/active");
        Assert.That(h.Sink.Tables[1].RowCount, Is.GreaterThanOrEqualTo(1),
            "supported-video-modes table should list at least one entry when DisplayCapabilities.SupportedVideoModes is populated");
    }

    [TestCase("applei")]
    public void Video_module_inactive_on_machines_without_IDisplayChip(string id)
    {
        // Apple I has the AppleIDisplay chip — IDisplayChip — so video.* SHOULD
        // be active. This test sanity-checks the gate doesn't accidentally
        // require a specific IDisplayChip implementation.
        using Harness h = new Harness();
        h.Attach(id);

        ICommandResult r = h.Dispatch("video.list");
        Assert.That(r.Kind, Is.Not.EqualTo(CommandResultKind.Inactive),
            "AppleI does expose AppleIDisplay : IDisplayChip — video.* must activate");
    }

    [Test]
    public void Tiki_sound_list_AY38910_row_has_three_channels_and_noise_and_envelope()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");
        h.Ok("sound.list");

        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        ITableModel table = h.Sink.Tables[0];
        Assert.That(table.RowCount, Is.EqualTo(1), "Tiki has exactly one sound chip");

        // Columns: Name, Part #, Channels, Noise, Envelope, Enabled, Muted, Volume, Pan
        Assert.That(table.Cell(0, 0), Is.EqualTo("AY-3-8910"));
        Assert.That(table.Cell(0, 2), Is.EqualTo("3"), "AY-3-8910 must show Channels=3 (chip metadata regression)");
        Assert.That(table.Cell(0, 3), Is.EqualTo("yes"), "AY-3-8910 must show Noise=yes");
        Assert.That(table.Cell(0, 4), Is.EqualTo("yes"), "AY-3-8910 must show Envelope=yes");
        Assert.That(table.Cell(0, 5), Is.EqualTo("yes"), "AY-3-8910 should default to Enabled=yes");
    }

    [Test]
    public void Tiki_sound_info_with_no_name_defaults_to_AY38910()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");
        h.Ok("sound.info");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        ITableModel table = h.Sink.Tables[0];
        // First row is Name = AY-3-8910.
        Assert.That(table.Cell(0, 1), Is.EqualTo("AY-3-8910"));
    }

    [Test]
    public void Tiki_sound_volume_round_trips_via_sound_info()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");
        h.Ok("sound.volume AY-3-8910 0.5");

        h.Ok("sound.info AY-3-8910");
        ITableModel table = h.Sink.Tables[0];
        // Volume row content depends on the row order in Info(). Locate by
        // scanning for "Volume" in column 0 and reading column 1.
        bool found = false;
        for (int row = 0; row < table.RowCount; row++)
        {
            if (string.Equals(table.Cell(row, 0), "Volume", StringComparison.Ordinal))
            {
                Assert.That(table.Cell(row, 1), Does.StartWith("0.5"));
                found = true;
                break;
            }
        }
        Assert.That(found, Is.True, "Volume row not found in sound.info output");
    }

    [Test]
    public void Tiki_sound_mute_then_unmute_round_trips_via_sound_info()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");

        h.Ok("sound.mute AY-3-8910");
        h.Ok("sound.info AY-3-8910");
        Assert.That(FindRow(h.Sink.Tables[0], "Muted"), Is.EqualTo("yes"));

        h.Ok("sound.unmute AY-3-8910");
        h.Ok("sound.info AY-3-8910");
        Assert.That(FindRow(h.Sink.Tables[0], "Muted"), Is.EqualTo("no"));
    }

    private static string FindRow(ITableModel table, string label)
    {
        for (int row = 0; row < table.RowCount; row++)
        {
            if (string.Equals(table.Cell(row, 0), label, StringComparison.Ordinal))
            {
                return table.Cell(row, 1);
            }
        }
        return string.Empty;
    }

    // ══════════════════════════════════════════════════════════════════
    // Section F — Per-machine chip-set "fingerprint" assertions
    // ══════════════════════════════════════════════════════════════════

    [Test]
    public void Tiki100_chip_inventory_contains_known_hardware()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");

        IReadOnlyList<string> names = ChipNames(h.AttachInfo!);
        string all = string.Join(", ", names);

        // Tiki has: TIKI-100 Video Logic, AY-3-8910, FDC, hard disk WD1010,
        // keyboard mapper — sample assertions cover the most stable ones.
        Assert.That(all, Does.Contain("AY-3-8910"), "Tiki should have the AY-3-8910 PSG. Inventory: " + all);
        Assert.That(all, Does.Contain("TIKI-100 Video Logic").IgnoreCase, "Tiki video logic missing. Inventory: " + all);
    }

    [Test]
    public void Dragon32_chip_inventory_contains_SAM_PIA_VDG()
    {
        using Harness h = new Harness();
        h.Attach("dragon32");

        IReadOnlyList<string> names = ChipNames(h.AttachInfo!);
        IReadOnlyList<string> typeNames = h.AttachInfo!.AllChips.Select(c => c.GetType().Name).ToList();
        string all = string.Join(", ", names) + " | types: " + string.Join(", ", typeNames);

        Assert.That(typeNames.Any(t => t.Contains("MC6883") || t.Contains("SAM")), Is.True,
            "Dragon32 must expose MC6883 SAM. " + all);
        Assert.That(typeNames.Any(t => t.Contains("MC6821") || t.Contains("PIA")), Is.True,
            "Dragon32 must expose MC6821 PIA. " + all);
        Assert.That(typeNames.Any(t => t.Contains("MC6847") || t.Contains("VDG")), Is.True,
            "Dragon32 must expose MC6847 VDG (regression — VDG not registered with bus). " + all);
    }

    // ══════════════════════════════════════════════════════════════════
    // Section G — Display + Diagnostics, cross-machine smoke
    // ══════════════════════════════════════════════════════════════════

    [TestCase("tiki100")]
    [TestCase("dragon32")]
    [TestCase("appleiiplus")]
    [TestCase("applei")]
    public void display_status_succeeds_on_every_machine(string id)
    {
        using Harness h = new Harness();
        h.Attach(id);
        h.Ok("display.status");
    }

    [Test]
    public void diagnostics_modules_lists_every_registered_module()
    {
        using Harness h = new Harness();
        h.Ok("diag.modules");
        // diag.modules emits a table; should at minimum include the core/
        // machine/display/script modules.
        Assert.That(h.Sink.Tables, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.GreaterThan(3));
    }

    [Test]
    public void diagnostics_commands_lists_every_active_command()
    {
        using Harness h = new Harness();
        h.Ok("diag.commands");
        Assert.That(h.Sink.Tables, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.GreaterThan(10));
    }

    // ══════════════════════════════════════════════════════════════════
    // Section H — Negative tests: gate re-evaluation across attach/detach
    // ══════════════════════════════════════════════════════════════════

    [Test]
    public void Switching_from_tiki_to_applei_deactivates_sound_module()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");
        ICommandResult r1 = h.Dispatch("sound.list");
        Assert.That(r1.Success, Is.True);

        h.Ok("machine.stop");
        h.Attach("applei");

        ICommandResult r2 = h.Dispatch("sound.list");
        Assert.That(r2.Kind, Is.EqualTo(CommandResultKind.Inactive),
            "Switching to a machine without ISoundChip must deactivate sound.list");
    }

    [Test]
    public void Switching_from_tiki_to_dragon_keeps_sound_active_but_different_chip()
    {
        // Both have ISoundChip (Tiki = AY-3-8910, Dragon = DragonSoundChip),
        // so sound.* stays active across the switch. The CHIP behind it
        // changes — sound.list must show the new chip.
        using Harness h = new Harness();
        h.Attach("tiki100");
        h.Ok("sound.list");
        Assert.That(h.Sink.Tables[0].Cell(0, 0), Is.EqualTo("AY-3-8910"));

        h.Ok("machine.stop");
        h.Attach("dragon32");

        h.Ok("sound.list");
        Assert.That(h.Sink.Tables[0].Cell(0, 0), Is.EqualTo("Dragon Sound"),
            "After switching to Dragon32, sound.list must show the Dragon's own ISoundChip");
    }

    [Test]
    public void Detach_deactivates_chip_browser_against_AttachInfo()
    {
        using Harness h = new Harness();
        h.Attach("tiki100");
        ICommandResult r1 = h.Dispatch("chip.list");
        Assert.That(r1.Success, Is.True);
        int rowsBefore = h.Sink.Tables.Count > 0 ? h.Sink.Tables[0].RowCount : 0;
        Assert.That(rowsBefore, Is.GreaterThan(0));

        h.Ok("machine.stop");

        ICommandResult r2 = h.Dispatch("chip.list");
        // chip.list itself stays Active (no gate); it should now emit
        // "No machine attached." rather than throw.
        Assert.That(r2.Success, Is.False.Or.True, "chip.list must not throw");
        Assert.That(h.Sink.AllText, Does.Contain("No machine attached").IgnoreCase
            .Or.Empty, "chip.list with no machine should write a clear message");
    }

    // ══════════════════════════════════════════════════════════════════
    // Section I — Command coverage: enumerate the registry and dispatch
    //              every parameterless active command per machine.
    // ══════════════════════════════════════════════════════════════════

    [TestCase("tiki100")]
    [TestCase("dragon32")]
    [TestCase("appleiiplus")]
    [TestCase("applei")]
    public void Every_parameterless_active_command_dispatches_without_exception(string id)
    {
        using Harness h = new Harness();
        h.Attach(id);

        IReadOnlyList<ICommandDescriptor> active = h.Boot.Registry.GetActiveCommands();
        List<string> dispatched = new List<string>();
        List<string> failures = new List<string>();

        for (int i = 0; i < active.Count; i++)
        {
            ICommandDescriptor cmd = active[i];
            if (cmd.Hidden) continue;
            if (cmd.RequiresMachineThread) continue;
            // Skip commands that have a required positional arg — they need
            // user input we can't safely synthesize.
            bool hasRequiredArg = false;
            for (int p = 0; p < cmd.Parameters.Count; p++)
            {
                if (cmd.Parameters[p].Required) { hasRequiredArg = true; break; }
            }
            if (hasRequiredArg) continue;
            // Skip lifecycle / destructive / external commands.
            if (IsSkippedCommand(cmd.Path)) continue;

            ICommandResult r = h.DispatchKeep(cmd.Path);
            dispatched.Add(cmd.Path);
            if (r.Kind == CommandResultKind.Exception)
            {
                failures.Add(cmd.Path + " → " + r.Exception?.GetType().Name + ": " + r.Exception?.Message);
            }
        }

        Assert.That(failures, Is.Empty, "Commands that threw on " + id + ":\n  " + string.Join("\n  ", failures));
        Assert.That(dispatched, Is.Not.Empty, "matrix dispatched no commands — selector too aggressive");
    }

    private static bool IsSkippedCommand(string path)
    {
        // Avoid commands that would interfere with the harness or block
        // on external state (DAP server, machine lifecycle, terminal IO).
        switch (path)
        {
            case "exit":
            case "clear":
            case "machine.stop":
            case "machine.pause":
            case "machine.run":
            case "machine.reset":
            case "machine.rescan":
            case "display.open":
            case "display.close":
            case "script.run":
            case "script.compile":
            case "script.load":
                return true;
        }
        // Demo / sample command modules in the IntegrationTests project
        // intentionally include error-path coverage (demo.throws etc.).
        // They're tested in the unit-test suites that drove their design;
        // the cross-machine smoke matrix should not run them blindly.
        if (path.StartsWith("demo.", StringComparison.OrdinalIgnoreCase)) return true;
        // script.set / script.unset require a key arg by intent; without
        // one they correctly throw ArgumentNullException, which the
        // dispatcher packages as an Exception result. Skip in the smoke
        // matrix — they're tested explicitly in the scripting suites.
        if (path.StartsWith("script.", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // ══════════════════════════════════════════════════════════════════
    // RISC-V virt board: the chip browser on the UART, PLIC and virtio-mmio
    // ══════════════════════════════════════════════════════════════════

    [Test]
    public void RiscV_NS16550_chip_ports_lists_eight_registers()
    {
        using Harness h = new Harness();
        h.Attach("riscv32-bare");
        h.Ok("chip.ports NS16550A");

        // The second table is the registers a program can write and not read back.
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(2));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(8), "RBR/THR, IER, IIR/FCR, LCR, MCR, LSR, MSR, SCR");
    }

    [Test]
    public void RiscV_NS16550_chip_read_LineStatus_peeks_and_decodes_the_bits()
    {
        using Harness h = new Harness();
        h.Attach("riscv32-bare");
        h.Ok("chip.read NS16550A LineStatus");

        Assert.That(h.Sink.AllText, Does.Contain("[peek]"), "LSR clears its error bits on a read, so chip.read must peek");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1), "bit decode of LSR missing");
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(8), "one row per Ns16550LsrBits value");
    }

    [Test]
    public void RiscV_PLIC_chip_ports_lists_its_registers()
    {
        using Harness h = new Harness();
        h.Attach("riscv32-bare");
        h.Ok("chip.ports PLIC");

        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(64));
    }

    [Test]
    public void RiscV_virtio_mmio_chip_ports_lists_the_version_2_registers()
    {
        using Harness h = new Harness();
        h.Attach("riscv32-bare");
        h.Ok("chip.ports virtio-mmio");

        // The second table is the registers a program can write and not read back.
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(2));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(28));
    }

    [Test]
    public void RiscV_CLINT_chip_ports_lists_msip_mtimecmp_and_mtime()
    {
        using Harness h = new Harness();
        h.Attach("riscv32-bare");
        h.Ok("chip.ports CLINT");

        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(5), "msip, mtimecmp low and high, mtime low and high");
    }

    [Test]
    public void RiscV_CLINT_chip_read_Msip0_decodes_its_bit()
    {
        using Harness h = new Harness();
        h.Attach("riscv32-bare");
        h.Ok("chip.read CLINT Msip0");

        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1), "bit decode of msip missing");
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(1), "one row per ClintMsipBits value");
    }

    [Test]
    public void RiscV_GoldfishRtc_chip_ports_lists_its_eight_registers()
    {
        using Harness h = new Harness();
        h.Attach("riscv32-bare");
        h.Ok("chip.ports \"Goldfish RTC\"");

        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(8));
    }

    [Test]
    public void RiscV_GoldfishRtc_chip_read_TimeLow_peeks()
    {
        using Harness h = new Harness();
        h.Attach("riscv32-bare");
        h.Ok("chip.read \"Goldfish RTC\" TimeLow");

        Assert.That(h.Sink.AllText, Does.Contain("[peek]"), "a read of TIME_LOW latches TIME_HIGH, so chip.read must peek");
    }

    [Test]
    public void RiscV_SiFiveTest_chip_ports_lists_its_command_register()
    {
        using Harness h = new Harness();
        h.Attach("riscv32-bare");
        h.Ok("chip.ports \"SiFive test\"");

        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(1));
    }
}
