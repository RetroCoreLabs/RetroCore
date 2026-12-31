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
using RetroCore.Machines.Sun3;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// Drives the Cli chip browser (<c>chip.list</c>, <c>chip.ports</c>,
/// <c>chip.read</c>) against a real Sun-3 machine and checks the chip
/// metadata the Sun-3 chips carry: every decorated chip is listed by its
/// <c>[Chip]</c> name, every register map has the expected number of rows,
/// and <c>chip.read</c> decodes the bits of the Enable and bus error
/// registers.
/// </summary>
[TestFixture]
[Category("CliIntegration")]
[Category("RealMachine")]
public sealed class Sun3ChipBrowserTests
{
    // Pin the machine type so its assembly is loaded by the time
    // CliIntegrationBootstrap scans the AppDomain for machines.
    private static readonly Type[] _pinned =
    {
        typeof(Sun3Machine),
    };

    /// <summary>
    /// The machine holds no PROM bytes of its own: fails the tests of this fixture with the
    /// standard text (which file, which folders were searched) when the boot PROM is not installed.
    /// </summary>
    [OneTimeSetUp]
    public void RequireRoms()
    {
        RetroCore.Testing.TestRoms.Require(typeof(Sun3Machine));
    }

    // Every chip on the Sun-3 bus that carries a [Chip] Name, with the
    // number of chip.ports rows its register map gives (0 = no flat map,
    // so chip.ports prints "declares no register map" and no table).
    private static readonly (string Name, int Rows)[] DecoratedChips =
    {
        ("Sun-3 IDPROM", 16),
        ("Sun-3 PGMAP", 0),
        ("Sun-3 SEGMAP", 0),
        ("Sun-3 CONTEXT", 1),
        ("Sun-3 ENABLE", 1),
        ("Sun-3 DIAG_LED", 1),
        ("Sun-3 BUSERR", 1),
        ("Sun-3 UDVMA", 1),
        ("Sun-3 VAC/BlockCopy stub", 4),
        ("Sun-3 MEMERR", 2),
        ("Sun-3 INTREG", 1),
        ("Sun LANCE", 6),
        ("Sun-3 OBIO PROM Mirror", 0),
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
    public void Sun3_chip_list_names_every_decorated_chip()
    {
        using Harness h = new Harness();
        h.Attach("sun3");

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
        Assert.That(listed, Does.Contain("Sun-3 SI Board"));
        Assert.That(listed, Does.Contain("Z8530 SCC"));
    }

    [Test]
    public void Sun3_chip_ports_row_count_matches_each_register_map()
    {
        using Harness h = new Harness();
        h.Attach("sun3");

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
    public void Sun3_Enable_chip_ports_lists_the_Enable_register()
    {
        using Harness h = new Harness();
        h.Attach("sun3");

        h.Ok("chip.ports \"Sun-3 ENABLE\"");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        ITableModel table = h.Sink.Tables[0];
        // Columns: Offset, Name, Access, Bits, Description.
        Assert.That(table.RowCount, Is.EqualTo(1));
        Assert.That(table.Cell(0, 1), Is.EqualTo("Enable"));
        Assert.That(table.Cell(0, 2), Is.EqualTo("ReadWrite"));
        Assert.That(table.Cell(0, 3), Is.EqualTo("Sun3EnableBits"));
    }

    [Test]
    public void Sun3_Enable_chip_read_auto_decodes_bits()
    {
        using Harness h = new Harness();
        h.Attach("sun3");

        h.Ok("chip.read \"Sun-3 ENABLE\" Enable");
        Assert.That(h.Sink.AllText, Does.Contain("[peek]"), "chip.read default must report [peek] mode");
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1), "auto-decode table missing on read of a [ChipRegisterBits] register");
        // One row per bit named in Sun3EnableBits: DIAG, FPA, COPY, VIDEO, CACHE, SDVMA, FPP, NOTBOOT.
        ITableModel bits = h.Sink.Tables[0];
        Assert.That(bits.RowCount, Is.EqualTo(8));
        List<string> names = new List<string>(bits.RowCount);
        for (int r = 0; r < bits.RowCount; r++) names.Add(bits.Cell(r, 1));
        Assert.That(names, Does.Contain("NotBoot"));
        Assert.That(names, Does.Contain("Diag"));
    }

    [Test]
    public void Sun3_BusError_chip_read_peeks_and_decodes_cause_bits()
    {
        using Harness h = new Harness();
        h.Attach("sun3");

        h.Ok("chip.ports \"Sun-3 BUSERR\"");
        Assert.That(h.Sink.Tables[0].Cell(0, 2), Is.EqualTo("ReadHasSideEffects"),
            "a read of BUSERR clears it, so the register must be flagged side-effecting");

        h.Ok("chip.read \"Sun-3 BUSERR\" Cause");
        Assert.That(h.Sink.AllText, Does.Contain("[peek]"));
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        // WATCHDOG, FPAENERR, FPABERR, VMEBUSERR, TIMEOUT, PROTERR, INVALID.
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(7));
    }

    [Test]
    public void Sun3_SI_board_chip_ports_lists_four_register_banks()
    {
        using Harness h = new Harness();
        h.Attach("sun3");

        h.Ok("chip.ports \"Sun-3 SI Board\"");
        // NCR 5380, both variants, onboard only, and the registers inside the onboard DMA chip.
        // The board of this machine is the onboard one, so the VME registers are not listed.
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(4));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(8), "NCR 5380 registers");
        Assert.That(h.Sink.Tables[1].RowCount, Is.EqualTo(2), "FIFO count + CSR");
        Assert.That(h.Sink.Tables[2].RowCount, Is.EqualTo(3), "onboard UDC + FIFO data");
        Assert.That(h.Sink.Tables[3].RowCount, Is.EqualTo(39), "Am9516 registers");
        Assert.That(h.Sink.AllText, Does.Contain("[NCR 5380]"));
    }

    [Test]
    public void Sun3_SI_board_chip_read_Csr_auto_decodes_bits()
    {
        using Harness h = new Harness();
        h.Attach("sun3");

        h.Ok("chip.read \"Sun-3 SI Board\" Csr");
        Assert.That(h.Sink.AllText, Does.Contain("[peek]"));
        Assert.That(h.Sink.Tables, Has.Count.EqualTo(1));
        Assert.That(h.Sink.Tables[0].RowCount, Is.EqualTo(15));
    }

    /// <summary>
    /// A file name alone is looked for in the folder of the chosen device type, and without a type in the
    /// folder of every kind of device the SCSI target takes.
    /// </summary>
    /// <param name="type">The <c>--type</c> option, or nothing.</param>
    [TestCase(" --type cdrom")]
    [TestCase("")]
    public void Sun3_machine_mount_finds_a_bare_name_in_the_folder_of_the_type(string type)
    {
        string home = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sun3-home-" + Guid.NewGuid().ToString("N"));
        try
        {
            using Harness h = new Harness();
            h.Attach("sun3");
            // The machine has its PROM from the user's data folder; the disc must never be written there.
            using RetroCore.Abstractions.Paths.RetroCorePaths.FoldersScope folders =
                RetroCore.Abstractions.Paths.RetroCorePaths.UseFoldersUntilDisposed(home, home);
            string cd = RetroCore.Abstractions.Paths.RetroCorePaths.GetDeclaredMediaPath(
                typeof(Sun3Machine), RetroCore.Abstractions.Machines.MachineMediaType.OpticalDisks);
            Assert.That(cd, Does.StartWith(home));
            System.IO.Directory.CreateDirectory(cd);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(cd, "bare.iso"), new byte[64 * 2048]);

            h.Ok("machine.mount scsi bare.iso --unit 6" + type);
            Assert.That(h.Sink.Errors, Is.Empty, h.Sink.AllText);
            Assert.That(h.Sink.AllText, Does.Contain("as cdrom"));
            h.Ok("machine.unmount scsi --unit 6");
        }
        finally
        {
            if (System.IO.Directory.Exists(home)) System.IO.Directory.Delete(home, recursive: true);
        }
    }

    /// <summary>
    /// <c>machine.slots</c> lists the drive models a SCSI disk can be, and
    /// <c>machine.mount --model</c> puts that model on the target: the slot
    /// table then shows it next to the device type.
    /// </summary>
    [Test]
    public void Sun3_machine_mount_model_puts_that_drive_on_the_target()
    {
        string image = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sun3-model-" + Guid.NewGuid().ToString("N") + ".img");
        System.IO.File.WriteAllBytes(image, new byte[1024 * 1024]);
        try
        {
            using Harness h = new Harness();
            h.Attach("sun3");

            h.Ok("machine.slots");
            Assert.That(h.Sink.AllText, Does.Contain("disk drive models (machine.mount --model, default Sun3Disk):"));
            Assert.That(h.Sink.AllText, Does.Contain("Micropolis1375"));

            h.Ok("machine.mount scsi \"" + image + "\" --unit 1 --type disk --model Micropolis1375");
            Assert.That(h.Sink.Errors, Is.Empty, h.Sink.AllText);
            Assert.That(h.Sink.AllText, Does.Contain("as disk (Micropolis1375)"));

            h.Ok("machine.slots");
            ITableModel table = h.Sink.Tables[0];
            bool found = false;
            for (int r = 0; r < table.RowCount; r++)
            {
                if (table.Cell(r, 0) == "scsi" && table.Cell(r, 2) == "1")
                {
                    Assert.That(table.Cell(r, 3), Is.EqualTo("disk/Micropolis1375"));
                    found = true;
                }
            }
            Assert.That(found, Is.True, "machine.slots has no row for scsi unit 1");

            // Eject before the harness stops the machine, so the image file is let go.
            h.Ok("machine.unmount scsi --unit 1");
        }
        finally
        {
            System.IO.File.Delete(image);
        }
    }

    /// <summary>
    /// A drive model the disk type does not list is refused with an error.
    /// </summary>
    [Test]
    public void Sun3_machine_mount_unknown_model_is_refused()
    {
        string image = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sun3-model-" + Guid.NewGuid().ToString("N") + ".img");
        System.IO.File.WriteAllBytes(image, new byte[1024 * 1024]);
        try
        {
            using Harness h = new Harness();
            h.Attach("sun3");

            h.Dispatch("machine.mount scsi \"" + image + "\" --unit 1 --type disk --model NoSuchDrive");
            Assert.That(h.Sink.AllText, Does.Contain("Mount refused"));
        }
        finally
        {
            System.IO.File.Delete(image);
        }
    }
}
