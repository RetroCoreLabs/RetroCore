//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Machines.Base;
using RetroCore.Machines.PCAT;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// retrocore-cli's <c>machine.mount</c> on the PC/AT CD-ROM drive: a CUE sheet with its BIN
/// mounts, and a BIN alone is refused with the plain message that names the CUE sheet beside it.
/// The desktop app's Media tab goes through the same machine calls (see
/// <c>MediaPickerWindowTests.StorageWindowMount_PcAtCdRom_MountsTheCue_AndTellsALoneBinToMountTheCue</c>
/// in the desktop app's tests).
/// </summary>
/// <remarks>
/// The disc is a two-sector test file written to a folder of its own under the system temporary
/// folder and removed afterwards. Settings go to a temporary folder and the user's own settings
/// folder is refused, with no battery, so nothing is written under Documents\RetroCore.
/// </remarks>
[TestFixture]
[Category("CliIntegration")]
[NonParallelizable]
public sealed class PcAtCdRomMountTests
{
    // Pin the machine type so its assembly is loaded when the bootstrap scans for machines.
    private static readonly Type _pin = typeof(PcAt486Machine);

    private string? _settingsRoot;
    private string _folder = string.Empty;

    [OneTimeSetUp]
    public void KeepOutOfTheUserSettings()
    {
        _settingsRoot = RetroCore.Testing.TestSettingsFolder.UseNew(nameof(PcAtCdRomMountTests));
    }

    [OneTimeTearDown]
    public void PutSettingsBack()
    {
        RetroCore.Testing.TestSettingsFolder.PutBack();
    }

    [SetUp]
    public void MakeDisc()
    {
        _folder = Path.Combine(_settingsRoot!, "disc");
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(Path.Combine(_folder, "GAME.BIN"), new byte[2 * 2352]);
        File.WriteAllText(Path.Combine(_folder, "GAME.CUE"), "FILE \"GAME.BIN\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n");
    }

    [Test]
    public void MachineMount_Cue_MountsTheDisc()
    {
        RecordingSink sink = new RecordingSink();
        CliBootstrapResult boot = Start(sink);
        try
        {
            string cue = Path.Combine(_folder, "GAME.CUE");
            boot.Dispatcher.InvokeText("machine.mount cdrom \"" + cue + "\" --readonly=true", boot.Context);

            Assert.That(sink.Errors, Is.Empty, "machine.mount of the CUE sheet");
            Assert.That(sink.AllText, Does.Contain("Mounted GAME.CUE on slot 'cdrom' unit 0"));
            PcAt486Machine machine = (PcAt486Machine)boot.Session.Current!;
            Assert.That(machine.CdRomDrive!.Medium!.TrackCount, Is.EqualTo(1));
        }
        finally
        {
            Stop(boot);
        }
    }

    /// <summary>A file name alone is looked for in the machine's CD folder, the one the documents name.</summary>
    [Test]
    public void MachineMount_ABareName_IsFoundInTheCdFolder()
    {
        RecordingSink sink = new RecordingSink();
        CliBootstrapResult boot = Start(sink);
        // The machine has its ROMs from the user's data folder; the disc must never be written there.
        string home = Path.Combine(_settingsRoot!, "home");
        using RetroCorePaths.FoldersScope folders = RetroCorePaths.UseFoldersUntilDisposed(home, home);
        try
        {
            string cd = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt486Machine)), "CD");
            Assert.That(cd, Does.StartWith(home));
            Directory.CreateDirectory(cd);
            File.WriteAllBytes(Path.Combine(cd, "BARE.ISO"), new byte[4 * 2048]);
            boot.Dispatcher.InvokeText("machine.mount cdrom BARE.ISO", boot.Context);

            Assert.That(sink.Errors, Is.Empty);
            Assert.That(sink.AllText, Does.Contain("Mounted BARE.ISO on slot 'cdrom' unit 0"));
        }
        finally
        {
            Stop(boot);
        }
    }

    [Test]
    public void MachineMount_LoneBin_IsToldToMountTheCue()
    {
        RecordingSink sink = new RecordingSink();
        CliBootstrapResult boot = Start(sink);
        try
        {
            string bin = Path.Combine(_folder, "GAME.BIN");
            boot.Dispatcher.InvokeText("machine.mount cdrom \"" + bin + "\"", boot.Context);

            Assert.That(sink.Errors.Count, Is.EqualTo(1), "one refusal");
            Assert.That(sink.Errors[0], Does.Contain("Mount GAME.CUE instead"), "the plain message names the CUE sheet");
            Assert.That(((PcAt486Machine)boot.Session.Current!).IsMounted("cdrom", 0), Is.False);
        }
        finally
        {
            Stop(boot);
        }
    }

    // Starts the PC/AT 486 with its CD-ROM drive fitted, the way retrocore-cli starts it.
    private static CliBootstrapResult Start(RecordingSink sink)
    {
        CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = sink, Prompter = new ScriptedPrompter() });
        _ = _pin;
        boot.Dispatcher.InvokeText("machine.start pcat486 --args=--cdrom=true", boot.Context);
        Assert.That(boot.Session.Current, Is.InstanceOf<PcAt486Machine>(), "machine.start pcat486: " + string.Join(" | ", sink.Errors));
        Assert.That(((PcAt486Machine)boot.Session.Current!).CdRomDrive, Is.Not.Null, "--cdrom=true fits the drive");
        sink.Clear();
        return boot;
    }

    private static void Stop(CliBootstrapResult boot)
    {
        if (boot.Session.IsAttached)
        {
            boot.Dispatcher.InvokeText("machine.stop", boot.Context);
        }
    }
}
