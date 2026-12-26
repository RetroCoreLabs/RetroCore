//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using RetroCore.Machines.PCAT;
using NUnit.Framework;
using RetroCore.Machines.PCXT;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// The OS setups checked into the PC/AT and PC/XT packages (<c>setups/&lt;board&gt;/&lt;name&gt;/</c>):
/// one per operating system the long tests boot or install, for the user to start from the
/// Setups tab of the settings window. Each is read by the program's own setups code and put on
/// its board through the same start path the desktop app and retrocore-cli use.
/// </summary>
/// <remarks>
/// <para>Everything runs on a temporary settings root; the user's own settings folder is refused,
/// with no battery, so nothing is written under Documents\RetroCore. The setups name the images
/// under their plain names (the user's copies); the tests' own images carry the
/// <c>unittest-</c> prefix and no setup names one.</para>
/// </remarks>
[TestFixture]
[Category("CliIntegration")]
[NonParallelizable]
public sealed class OsSetupsTests
{
    // Pin the machine types so their assemblies are loaded when the bootstrap scans for machines.
    private static readonly Type[] _pins = { typeof(PcAt386Machine), typeof(PcXtMachine) };

    private string _root = string.Empty;

    /// <summary>The boards with checked-in setups, and the package folder that holds each.</summary>
    private static readonly string[][] Boards =
    {
        new[] { "pcat286", "RetroCore.Machines.PCAT" },
        new[] { "pcat386", "RetroCore.Machines.PCAT" },
        new[] { "pcat486-cs4031", "RetroCore.Machines.PCAT" },
        new[] { "pcxt", "RetroCore.Machines.PCXT" },
    };

    [OneTimeSetUp]
    public void KeepOutOfTheUserSettings()
    {
        MachineBase.NoBatteryInThisProcess = true;
        _root = Path.Combine(Path.GetTempPath(), "RetroCoreOsSetupsTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        MachineConfigStore.RootForThisProcess = _root;
        MachineConfigStore.RefuseUserSettingsFolder = true;
    }

    [OneTimeTearDown]
    public void PutSettingsBack()
    {
        MachineBase.NvramDirectoryForProgram = null;
        MachineConfigStore.RefuseUserSettingsFolder = false;
        MachineConfigStore.RootForThisProcess = null;
        MachineBase.NoBatteryInThisProcess = false;
        string parent = Path.Combine(Path.GetTempPath(), "RetroCoreOsSetupsTests");
        if (Directory.Exists(parent))
        {
            DeleteFolder(parent);
        }
    }

    /// <summary>
    /// Every checked-in setup is read by the program's setups code as a setup of its board, and
    /// its cards, options and ROM choice go onto the board with no complaint. The images are not
    /// there in this test (only their names are checked: plain names, inside the Media folder).
    /// </summary>
    [Test]
    public void EveryCheckedInSetup_LoadsOnItsBoard_WithItsCardsAndOptions()
    {
        CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = new RecordingSink(), Prompter = new ScriptedPrompter() });
        _ = _pins;
        List<string> problems = new List<string>();
        int count = 0;
        for (int b = 0; b < Boards.Length; b++)
        {
            string board = Boards[b][0];
            string source = Path.Combine(PackageFolder(Boards[b][1]), "setups", board);
            MachineCatalogueEntry? entry = boot.Catalogue.FindById(board);
            Assert.That(entry, Is.Not.Null, "board " + board + " in the catalogue");
            MachineConfigKey key = MachineStartSettings.KeyFor(entry!);
            string[] dirs = Directory.GetDirectories(source);
            Assert.That(dirs.Length, Is.GreaterThan(0), "setups of " + board + " in " + source);

            MachineConfigStore store = new MachineConfigStore(Path.Combine(_root, "load-" + board));
            store.Setups.EnsureSetups(key);
            Assert.That(store.Setups.CopyMissingSetups(key, source), Is.EqualTo(dirs.Length), board + ": every checked-in setup is copied in");
            List<MachineSetupInfo> list = store.Setups.List(key);
            for (int i = 0; i < list.Count; i++)
            {
                string name = list[i].Name;
                if (name == MachineSetupStore.DefaultSetupName) continue;
                count++;
                MachineConfig? config = store.Setups.ReadSetup(key, name);
                if (config == null)
                {
                    problems.Add(board + " '" + name + "': not read as a setup of the board");
                    continue;
                }
                CheckImageNames(board, name, store.Setups.MachineHome(key), config, problems);
                if (!store.LoadSetup(key, name, out string? loadProblem))
                {
                    problems.Add(board + " '" + name + "': " + loadProblem);
                    continue;
                }
                List<string> notes = Apply(store, entry!);
                for (int n = 0; n < notes.Count; n++)
                {
                    // The images are not in this temporary Media folder; anything else is a fault.
                    if (!notes[n].Contains("not found", StringComparison.OrdinalIgnoreCase))
                    {
                        problems.Add(board + " '" + name + "': " + notes[n]);
                    }
                }
            }
        }
        TestContext.Progress.WriteLine(count + " setups checked");
        Assert.That(count, Is.GreaterThanOrEqualTo(40), "the checked-in OS setups");
        Assert.That(problems, Is.Empty);
    }

    /// <summary>
    /// Every checked-in setup, with COPIES of the images it names from the user's media folders,
    /// starts on its board with every image found, and its BIOS runs: the machine runs 30
    /// million instructions without stopping.
    /// </summary>
    [Test]
    [Explicit("copies every setup's disk images (gigabytes) and runs each board; needs the PC/AT and PC/XT media folders")]
    public void EveryCheckedInSetup_StartsFromCopiesOfItsImages_AndRuns()
    {
        CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = new RecordingSink(), Prompter = new ScriptedPrompter() });
        List<string> problems = new List<string>();
        int count = 0;
        try
        {
            for (int b = 0; b < Boards.Length; b++)
            {
                string board = Boards[b][0];
                string source = Path.Combine(PackageFolder(Boards[b][1]), "setups", board);
                MachineCatalogueEntry entry = boot.Catalogue.FindById(board)!;
                MachineConfigKey key = MachineStartSettings.KeyFor(entry);
                string media = RetroCorePaths.GetMachineMediaRoot(key.FolderName);
                string[] dirs = Directory.GetDirectories(source);
                Array.Sort(dirs, StringComparer.Ordinal);
                for (int i = 0; i < dirs.Length; i++)
                {
                    count++;
                    string name = Path.GetFileName(dirs[i]);
                    string temp = Path.Combine(_root, "run-" + count);
                    try
                    {
                        MachineStartSettings start = MachineSetupTestCopy.Make(key, source, name, media, temp);
                        List<string> notes = Apply(start, entry, out MachineSession session);
                        MachineBase machine = (MachineBase)session.Current!;
                        for (int n = 0; n < notes.Count; n++)
                        {
                            problems.Add(board + " '" + name + "': " + notes[n]);
                        }
                        long ran = Run(machine, 30_000_000);
                        TestContext.Progress.WriteLine(board + " '" + name + "': ran " + ran + " instructions, " + machine.RunState);
                        if (ran < 30_000_000)
                        {
                            problems.Add(board + " '" + name + "': stopped after " + ran + " instructions (" + machine.RunState + ")");
                        }
                        session.Detach();
                        start.LetGo();
                    }
                    catch (Exception ex) when (ex is IOException || ex is InvalidOperationException)
                    {
                        problems.Add(board + " '" + name + "': " + ex.Message);
                    }
                    finally
                    {
                        MachineBase.NvramDirectoryForProgram = null;
                        if (Directory.Exists(temp))
                        {
                            DeleteFolder(temp);
                        }
                    }
                }
            }
        }
        finally
        {
            MachineBase.NvramDirectoryForProgram = null;
        }
        TestContext.Progress.WriteLine(count + " setups started");
        Assert.That(problems, Is.Empty);
    }

    // Deletes a temporary folder; copied CD and floppy images keep the read-only mark of their
    // source, which would stop the delete.
    private static void DeleteFolder(string folder)
    {
        string[] files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
        for (int i = 0; i < files.Length; i++)
        {
            File.SetAttributes(files[i], FileAttributes.Normal);
        }
        Directory.Delete(folder, recursive: true);
    }

    // The package folder in the repository, found by the package's name; a name that is not a
    // package throws. callerFile is no longer used for this.
    private static string PackageFolder(string package, [CallerFilePath] string callerFile = "")
    {
        return RetroCore.Testing.RepoFolders.Package(package);
    }

    // A setup names its images relative to Media, under their plain names: never a test's image.
    private static void CheckImageNames(string board, string name, string home, MachineConfig config, List<string> problems)
    {
        string media = Path.Combine(home, RetroCorePaths.MediaSubfolder);
        MountedImage[]? disks = config.Storage?.Disks;
        if (disks == null || disks.Length == 0)
        {
            problems.Add(board + " '" + name + "': names no disk");
            return;
        }
        for (int i = 0; i < disks.Length; i++)
        {
            string relative = Path.GetRelativePath(media, disks[i].Path);
            if (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal))
            {
                problems.Add(board + " '" + name + "': image outside Media: " + disks[i].Path);
            }
            if (Path.GetFileName(disks[i].Path).StartsWith("unittest-", StringComparison.OrdinalIgnoreCase))
            {
                problems.Add(board + " '" + name + "': names a test's image: " + disks[i].Path);
            }
        }
    }

    // Builds the board and applies the setup in use, as machine.start does; returns the notes.
    private static List<string> Apply(MachineConfigStore store, MachineCatalogueEntry entry)
    {
        MachineStartSettings start = new MachineStartSettings(new RetroCore.Abstractions.Printing.PrinterSettingsKeeper(),
            new RetroCore.Abstractions.Controllers.ControllerSettingsKeeper())
        {
            Store = store,
        };
        List<string> notes = Apply(start, entry, out MachineSession session);
        session.Detach();
        start.LetGo();
        MachineBase.NvramDirectoryForProgram = null;
        return notes;
    }

    // Builds the board with the setup's BIOS settings folder and applies the setup.
    private static List<string> Apply(MachineStartSettings start, MachineCatalogueEntry entry, out MachineSession session)
    {
        MachineBase.NvramDirectoryForProgram = start.NvramFolderFor;
        session = new MachineSession();
        session.Attach(entry);
        List<string> notes = new List<string>();
        start.ApplyToAttached(session.Current!, session.CurrentEntry, notes);
        return notes;
    }

    // Runs the machine on this thread, in steps, until it has run the count or stops.
    private static long Run(MachineBase machine, long count)
    {
        long done = 0;
        while (done < count)
        {
            long step = machine is PcXtMachine xt ? xt.Run(1_000_000) : ((PcAtMachineBase)machine).Run(1_000_000);
            if (step <= 0) break;
            done += step;
        }
        return done;
    }
}
