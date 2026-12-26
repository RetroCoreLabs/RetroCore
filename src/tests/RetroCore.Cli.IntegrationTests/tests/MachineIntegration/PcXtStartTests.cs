//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Machines.PCXT;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// The PC/XT under its id <c>pcxt</c>, started the way retrocore-cli starts a machine (the same
/// bootstrap, catalogue and <c>machine.start</c> command); and its old id <c>generic8086</c>,
/// removed on 2026-11-19, which must no longer start anything.
/// </summary>
/// <remarks>
/// Settings go to a temporary folder for the fixture and the user's own settings folder is
/// refused, with no battery, so starting the machine writes nothing under Documents\RetroCore.
/// </remarks>
[TestFixture]
[Category("CliIntegration")]
[NonParallelizable]
public sealed class PcXtStartTests
{
    // Pin the machine type so its assembly is loaded when the bootstrap scans for machines.
    private static readonly Type _pin = typeof(PcXtMachine);

    private string? _settingsRoot;

    [OneTimeSetUp]
    public void KeepOutOfTheUserSettings()
    {
        MachineBase.NoBatteryInThisProcess = true;
        _settingsRoot = Path.Combine(Path.GetTempPath(), "RetroCorePcXtStartTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_settingsRoot);
        MachineConfigStore.RootForThisProcess = _settingsRoot;
        MachineConfigStore.RefuseUserSettingsFolder = true;
    }

    [OneTimeTearDown]
    public void PutSettingsBack()
    {
        MachineConfigStore.RefuseUserSettingsFolder = false;
        MachineConfigStore.RootForThisProcess = null;
        MachineBase.NoBatteryInThisProcess = false;
        if (_settingsRoot != null && Directory.Exists(_settingsRoot))
        {
            Directory.Delete(_settingsRoot, recursive: true);
        }
        string parent = Path.Combine(Path.GetTempPath(), "RetroCorePcXtStartTests");
        if (Directory.Exists(parent) && Directory.GetFileSystemEntries(parent).Length == 0)
        {
            Directory.Delete(parent);
        }
    }

    [Test]
    public void MachineStart_pcxt_AttachesThePcXt()
    {
        RecordingSink sink = new RecordingSink();
        CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = sink, Prompter = new ScriptedPrompter() });
        _ = _pin;

        ICommandResult result = boot.Dispatcher.InvokeText("machine.start pcxt", boot.Context);
        try
        {
            Assert.That(result.Success, Is.True, "machine.start pcxt: " + string.Join(" | ", sink.Errors));
            Assert.That(boot.Session.Current, Is.InstanceOf<PcXtMachine>());
            Assert.That(boot.Session.CurrentEntry!.Id, Is.EqualTo("pcxt"));
            Assert.That(boot.Session.CurrentEntry.DisplayName, Is.EqualTo("IBM PC/XT"));
        }
        finally
        {
            if (boot.Session.IsAttached)
            {
                boot.Dispatcher.InvokeText("machine.stop", boot.Context);
            }
        }
    }

    [Test]
    public void MachineStart_generic8086_FailsWithAPlainMessage_AndStartsNothing()
    {
        RecordingSink sink = new RecordingSink();
        CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = sink, Prompter = new ScriptedPrompter() });

        // A command reports a refusal through its error output; the dispatcher's result says only
        // that the command ran without throwing (true here as for every refused command).
        boot.Dispatcher.InvokeText("machine.start generic8086", boot.Context);

        Assert.That(boot.Session.IsAttached, Is.False, "the old id must not start the PC/XT");
        Assert.That(sink.Errors, Does.Contain("No machine with id 'generic8086' in the catalogue."));
        Assert.That(boot.Catalogue.FindById("generic8086"), Is.Null);
        Assert.That(boot.Catalogue.FindById("pcxt"), Is.Not.Null);
    }
}
