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
using RetroCore.Machines.Sun2;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// Drives the Cli chip browser (<c>chip.list</c>, <c>chip.ports</c>,
/// <c>chip.read</c>, <c>chip.write</c>) against a real Sun-2/120 machine and
/// checks the chip metadata the Sun-2 chips carry: every chip on the bus is
/// listed by its <c>[Chip]</c> name, every register map has the expected
/// number of rows, <c>chip.read</c> reaches the right bytes (the ID PROM's
/// strided layout) and decodes bits, and a peek of the bus error latch leaves
/// it in place while <c>--live</c> clears it.
/// </summary>
[TestFixture]
[Category("CliIntegration")]
[Category("RealMachine")]
public sealed class Sun2ChipBrowserTests
{
    // Pin the machine type so its assembly is loaded by the time
    // CliIntegrationBootstrap scans the AppDomain for machines.
    private static readonly Type[] _pinned =
    {
        typeof(Sun2Machine),
    };

    /// <summary>
    /// The machine holds no PROM bytes of its own: fails the tests of this fixture with the
    /// standard text (which file, which folders were searched) when the boot PROM is not installed.
    /// </summary>
    [OneTimeSetUp]
    public void RequireRoms()
    {
        RetroCore.Testing.TestRoms.Require(typeof(Sun2Machine));
    }

    // Every chip on the Sun-2/120 bus decorated in this package set, with the
    // number of chip.ports rows its register map gives (0 = no flat map, so
    // chip.ports prints "declares no register map" and no table).
    private static readonly (string Name, int Rows)[] DecoratedChips =
    {
        ("Sun-2 IDPROM", 16),
        ("Sun-2 SYSENABLE", 1),
        ("Sun-2 SEGMAP", 0),
        ("Sun-2 PGMAP", 0),
        ("Sun-2 CTX-USR", 1),
        ("Sun-2 CTX-SYS", 1),
        ("Sun-2 DIAG", 1),
        ("Sun-2 BUSERR", 1),
        ("Sun-2 SCSI Host Adapter", 5),
        ("Am9513", 20),
        ("BWTWO", 1),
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
    public void Sun2_chip_list_names_every_decorated_chip()
    {
        using Harness h = new Harness();
        h.Attach("sun2");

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
        Assert.That(listed, Does.Contain("MM58167B"));
    }

    [Test]
    public void Sun2_chip_ports_row_count_matches_each_register_map()
    {
        using Harness h = new Harness();
        h.Attach("sun2");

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
    public void Sun2_IDPROM_chip_read_reaches_the_strided_bytes()
    {
        using Harness h = new Harness();
        h.Attach("sun2");

        // Byte N sits at FC=3 (N << 11) | 0x08. The Sun-2/120 is Multibus,
        // machine type 0x01; Ethernet byte 3 is 0xDE; the checksum (XOR of
        // bytes 0 to 14) is 0xB2. A wrong stride would land on byte 0 (0x01)
        // or on a reserved 0xFF for the last two.
        h.Ok("chip.read \"Sun-2 IDPROM\" MachineType");
        Assert.That(h.Sink.AllText, Does.Contain("MachineType = ").And.Contain("01  [peek]"));

        h.Ok("chip.read \"Sun-2 IDPROM\" EthernetAddress3");
        Assert.That(h.Sink.AllText, Does.Contain("DE  [peek]"));

        h.Ok("chip.read \"Sun-2 IDPROM\" Checksum");
        Assert.That(h.Sink.AllText, Does.Contain("B2  [peek]"));
    }

    [Test]
    public void Sun2_SYSENABLE_chip_read_auto_decodes_bits()
    {
        using Harness h = new Harness();
        h.Attach("sun2");

        h.Ok("chip.ports \"Sun-2 SYSENABLE\"");
        // Columns: Offset, Name, Access, Bits, Description.
        Assert.That(h.Sink.Tables[0].Cell(0, 1), Is.EqualTo("SystemEnable"));
        Assert.That(h.Sink.Tables[0].Cell(0, 3), Is.EqualTo("Sun2SystemEnableWideBits"));

        h.Ok("chip.read \"Sun-2 SYSENABLE\" SystemEnable");
        Assert.That(h.Sink.AllText, Does.Contain("[peek]"));
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1), "auto-decode table missing on read of a [ChipRegisterBits] register");
        // EN.PARGEN, EN.INT1-3, EN.PARERR, EN.DVMA, EN.INT, BOOTn.
        ITableModel bits = h.Sink.Tables[0];
        Assert.That(bits.RowCount, Is.EqualTo(8));
        List<string> names = new List<string>(bits.RowCount);
        for (int r = 0; r < bits.RowCount; r++) names.Add(bits.Cell(r, 1));
        Assert.That(names, Does.Contain("NotBoot"));
        Assert.That(names, Does.Contain("EnableInterrupts"));
    }

    [Test]
    public void Sun2_BUSERR_peek_keeps_the_latch_and_live_read_clears_it()
    {
        using Harness h = new Harness();
        h.Attach("sun2");

        h.Ok("chip.ports \"Sun-2 BUSERR\"");
        Assert.That(h.Sink.Tables[0].Cell(0, 2), Is.EqualTo("ReadHasSideEffects"),
            "a read of the BUSERR low byte clears the latch, so it must be flagged side-effecting");

        // VALID | TIMEOUT, the value the machine latches on a bus timeout.
        h.Ok("chip.write \"Sun-2 BUSERR\" BusError 0x0084");

        h.Ok("chip.read \"Sun-2 BUSERR\" BusError");
        Assert.That(h.Sink.AllText, Does.Contain("0084  [peek]"));
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(5), "two parity bits, TIMEOUT, PROTERR and VALID");

        h.Ok("chip.read \"Sun-2 BUSERR\" BusError");
        Assert.That(h.Sink.AllText, Does.Contain("0084  [peek]"), "a peek must not clear the latch");

        h.Ok("chip.read \"Sun-2 BUSERR\" BusError --live");
        Assert.That(h.Sink.AllText, Does.Contain("0084  [live read]"));

        h.Ok("chip.read \"Sun-2 BUSERR\" BusError");
        Assert.That(h.Sink.AllText, Does.Contain("0000  [peek]"), "the live read DID clear the latch");
    }

    [Test]
    public void Sun2_SCSI_board_chip_read_InterfaceControl_auto_decodes_bits()
    {
        using Harness h = new Harness();
        h.Attach("sun2");

        h.Ok("chip.read \"Sun-2 SCSI Host Adapter\" InterfaceControl");
        Assert.That(h.Sink.AllText, Does.Contain("[peek]"));
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(16));
    }
}
