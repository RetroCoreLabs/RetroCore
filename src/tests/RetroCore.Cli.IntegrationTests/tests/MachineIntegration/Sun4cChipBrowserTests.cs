//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Machines.Sun4c;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// Drives the Cli chip browser (<c>chip.list</c>, <c>chip.ports</c>,
/// <c>chip.read</c>, <c>chip.write</c>) against a real Sun-4c machine (the
/// SPARCstation 1, the model with audio and Ethernet on the board) and checks
/// the chip metadata the Sun-4c chips carry: every chip on the bus is listed by
/// its <c>[Chip]</c> name, every register map has the expected number of rows,
/// <c>chip.read</c> decodes bits, and a peek of a side-effecting register
/// leaves it in place while <c>--live</c> changes it.
/// </summary>
[TestFixture]
[Category("CliIntegration")]
[Category("RealMachine")]
public sealed class Sun4cChipBrowserTests
{
    // The SPARCstation 1 is the Sun-4c model that has every on-board chip:
    // the 79C30A audio chip and the LANCE are not on every model.
    private const string MachineId = "sun4c-ss1";

    // Pin the machine types so their assembly is loaded by the time
    // CliIntegrationBootstrap scans the AppDomain for machines.
    private static readonly Type[] _pinned =
    {
        typeof(Sun4cMachine),
        typeof(Sun4cSS1Machine),
    };

    // Every chip on the SPARCstation 1 bus with a register map, with the number
    // of chip.ports rows its maps give together (0 = no map, so chip.ports
    // prints "declares no register map" and no table). The two Z8530s share one name and have an indirect map, so
    // they are checked by name only.
    private static readonly (string Name, int Rows)[] DecoratedChips =
    {
        ("MK48T02", 8),
        ("Sun4cCounterTimer", 4),
        ("Sun-4c Memory Error Register", 1),  // Parity (offset 3); MER (offset 7) is on the SS2 and IPX only
        ("Sun-4c Interrupt Register", 1),
        ("Intel 82072", 14),
        ("Sun-4c Auxiliary I/O", 1),
        ("Am79C30A", 59),
        ("Sun LANCE", 6),
        ("CGTHREE", 24),
    };

    // ───────────────────── Harness with capturing sink ──────────────────

    private sealed class CapturingSink : ICommandOutputSink
    {
        public readonly List<string> Lines = new List<string>();
        public readonly List<string> Errors = new List<string>();
        public readonly List<ITableModel> Tables = new List<ITableModel>();

        public void Clear()
        {
            Lines.Clear();
            Errors.Clear();
            Tables.Clear();
        }

        public void WriteText(string text) { if (text != null) Lines.Add(text); }
        public void WriteLine(string line) => Lines.Add(line ?? string.Empty);
        public void WriteError(string message) => Errors.Add(message ?? string.Empty);
        public void WriteTable(ITableModel table) => Tables.Add(table);
        public void WriteTree(ITreeModel tree) { }
        public void WriteProgress(IProgressModel progress) { }

        public string AllText
        {
            get
            {
                List<string> all = new List<string>(Lines.Count + Errors.Count);
                all.AddRange(Lines);
                all.AddRange(Errors);
                return string.Join('\n', all);
            }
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

        public ICommandResult Dispatch(string line)
        {
            Sink.Clear();
            return Boot.Dispatcher.InvokeText(line, Boot.Context);
        }

        /// <summary>
        /// Attach a machine; fail the test if it does not succeed.
        /// </summary>
        /// <param name="machineId">
        /// The machine id to pass to <c>machine.start</c>.
        /// </param>
        public void Attach(string machineId)
        {
            ICommandResult r = Dispatch("machine.start " + machineId);
            Assert.That(r.Success, Is.True,
                "machine.start " + machineId + " failed: " + string.Join(" | ", Sink.Errors));
        }

        /// <summary>
        /// Dispatch a command line and assert that it succeeded.
        /// </summary>
        /// <param name="line">
        /// The command line to run.
        /// </param>
        /// <returns>
        /// The command result.
        /// </returns>
        public ICommandResult Ok(string line)
        {
            ICommandResult r = Dispatch(line);
            string detail = r.ErrorMessage ?? r.Exception?.Message ?? string.Join(" | ", Sink.Errors);
            Assert.That(r.Success, Is.True, line + " — failed: " + r.Kind + " " + detail);
            return r;
        }

        public void Dispose()
        {
            if (Boot.Session.IsAttached) Boot.Dispatcher.InvokeText("machine.stop", Boot.Context);
        }
    }

    // ───────────────────────────── Tests ────────────────────────────────

    [Test]
    public void Sun4c_chip_list_names_every_decorated_chip()
    {
        using Harness h = new Harness();
        h.Attach(MachineId);

        h.Ok("chip.list");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1), "chip.list renders one table");
        ITableModel table = h.Sink.Tables[0];

        // Column 1 is the [Chip] Name (or the CLR class name when undecorated).
        List<string> listed = new List<string>(table.RowCount);
        for (int r = 0; r < table.RowCount; r++) listed.Add(table.Cell(r, 1));

        for (int i = 0; i < DecoratedChips.Length; i++)
        {
            Assert.That(listed, Does.Contain(DecoratedChips[i].Name),
                "chip.list is missing " + DecoratedChips[i].Name + "; listed: " + string.Join(", ", listed));
        }
        Assert.That(listed, Does.Contain("Z8530 SCC"));
        Assert.That(listed, Does.Contain("Sun ESP Board"));
    }

    [Test]
    public void Sun4c_chip_ports_row_count_matches_each_register_map()
    {
        using Harness h = new Harness();
        h.Attach(MachineId);

        for (int i = 0; i < DecoratedChips.Length; i++)
        {
            string name = DecoratedChips[i].Name;
            int rows = DecoratedChips[i].Rows;
            h.Ok("chip.ports \"" + name + "\"");
            if (rows == 0)
            {
                Assert.That(h.Sink.Tables, Is.Empty, name + " should declare no flat register map");
                Assert.That(h.Sink.AllText, Does.Contain("declares no register map"), name);
                continue;
            }
            int listed = 0;
            for (int t = 0; t < h.Sink.Tables.Count; t++) listed += h.Sink.Tables[t].RowCount;
            Assert.That(listed, Is.EqualTo(rows), name + " chip.ports row count");
        }
    }

    [Test]
    public void Sun4c_Interrupt_register_chip_read_auto_decodes_bits()
    {
        using Harness h = new Harness();
        h.Attach(MachineId);

        h.Ok("chip.ports \"Sun-4c Interrupt Register\"");
        // Columns: Offset, Name, Access, Bits, Description.
        Assert.That(h.Sink.Tables[0].Cell(0, 1), Is.EqualTo("Interrupt"));
        Assert.That(h.Sink.Tables[0].Cell(0, 2), Is.EqualTo("ReadWrite"));
        Assert.That(h.Sink.Tables[0].Cell(0, 3), Is.EqualTo("Sun4cInterruptBits"));

        h.Ok("chip.read \"Sun-4c Interrupt Register\" Interrupt");
        Assert.That(h.Sink.AllText, Does.Contain("[peek]"));
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1), "auto-decode table missing on read of a [ChipRegisterBits] register");
        // ENA_INT, SOFT_INT1/4/6, ENA_CLK10, ENA_CLK14.
        ITableModel bits = h.Sink.Tables[0];
        Assert.That(bits.RowCount, Is.EqualTo(6));
        List<string> names = new List<string>(bits.RowCount);
        for (int r = 0; r < bits.RowCount; r++) names.Add(bits.Cell(r, 1));
        Assert.That(names, Does.Contain("EnableInterrupts"));
        Assert.That(names, Does.Contain("EnableClock14"));
    }

    [Test]
    public void Sun4c_Parity_peek_keeps_the_error_bits_and_live_read_clears_them()
    {
        using Harness h = new Harness();
        h.Attach(MachineId);

        h.Ok("chip.ports \"Sun-4c Memory Error Register\"");
        Assert.That(h.Sink.Tables[0].Cell(0, 2), Is.EqualTo("ReadHasSideEffects"),
            "a read of the parity byte clears E, M and A-D, so it must be flagged side-effecting");

        // E (bit 7) and lane D (bit 0).
        h.Ok("chip.write \"Sun-4c Memory Error Register\" Parity 0x81");

        h.Ok("chip.read \"Sun-4c Memory Error Register\" Parity");
        Assert.That(h.Sink.AllText, Does.Contain("81  [peek]"));
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(8), "E M T N A B C D");

        h.Ok("chip.read \"Sun-4c Memory Error Register\" Parity");
        Assert.That(h.Sink.AllText, Does.Contain("81  [peek]"), "a peek must not clear the error bits");

        h.Ok("chip.read \"Sun-4c Memory Error Register\" Parity --live");
        Assert.That(h.Sink.AllText, Does.Contain("81  [live read]"));

        h.Ok("chip.read \"Sun-4c Memory Error Register\" Parity");
        Assert.That(h.Sink.AllText, Does.Contain("00  [peek]"), "the live read DID clear the error bits");
    }

    [Test]
    public void Sun4c_CounterTimer_registers_are_flagged_side_effecting()
    {
        using Harness h = new Harness();
        h.Attach(MachineId);

        h.Ok("chip.ports \"Sun4cCounterTimer\"");
        ITableModel table = h.Sink.Tables[0];
        Assert.That(table.RowCount, Is.EqualTo(4));
        for (int r = 0; r < table.RowCount; r++)
        {
            // A read of the limit register clears L in both; a read of the counter clears nothing.
            bool limit = table.Cell(r, 1).StartsWith("Limit", StringComparison.Ordinal);
            Assert.That(table.Cell(r, 2), Is.EqualTo(limit ? "ReadHasSideEffects" : "ReadWrite"), table.Cell(r, 1));
            Assert.That(table.Cell(r, 3), Is.EqualTo("Sun4cCounterTimerBits"), table.Cell(r, 1));
        }
    }

    [Test]
    public void Sun4c_CGTHREE_peek_of_the_colour_map_does_not_step_and_live_read_does()
    {
        using Harness h = new Harness();
        h.Attach(MachineId);

        h.Ok("chip.read CGTHREE MasterControl");
        Assert.That(h.Sink.AllText, Does.Contain("00  [peek]"), "the register is cleared on reset");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(6), "divider, oscillator, cursor, timing, video, interrupt");

        // Reset loads a grey ramp: entry 5 is R = G = B = 0x05.
        h.Ok("chip.write CGTHREE DacAddress 0x05");
        h.Ok("chip.read CGTHREE DacPalette");
        Assert.That(h.Sink.AllText, Does.Contain("05  [peek]"));
        h.Ok("chip.read CGTHREE DacPalette");
        h.Ok("chip.read CGTHREE DacPalette");
        h.Ok("chip.read CGTHREE DacAddress");
        Assert.That(h.Sink.AllText, Does.Contain("05  [peek]"), "three peeks must not step the address");

        h.Ok("chip.read CGTHREE DacPalette --live");
        h.Ok("chip.read CGTHREE DacPalette --live");
        h.Ok("chip.read CGTHREE DacPalette --live");
        h.Ok("chip.read CGTHREE DacAddress");
        Assert.That(h.Sink.AllText, Does.Contain("06  [peek]"), "three live reads DID step the address");
    }
}
