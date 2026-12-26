//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Machines.Base;

using NUnit.Framework;

using RetroCore.Machines.PcFamily;
using RetroCore.Machines.PCXT;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// The modems' phone book saved with a PC-family machine's setup (<c>modem-phonebook</c>, the
/// table of the settings window) is in the machine's phone book when retrocore-cli builds the
/// machine, through the same start code as the desktop app.
/// </summary>
[TestFixture]
[Category("CliIntegration")]
[NonParallelizable]
public sealed class ModemPhoneBookSetupTests
{
    // Pin the machine type so its assembly is loaded when the bootstrap scans for machines.
    private static readonly Type[] _pins = { typeof(PcXtMachine) };

    private string _root = string.Empty;

    [OneTimeSetUp]
    public void KeepOutOfTheUserSettings()
    {
        MachineBase.NoBatteryInThisProcess = true;
        _root = Path.Combine(Path.GetTempPath(), "RetroCorePhoneBookTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        MachineConfigStore.RootForThisProcess = _root;
        MachineConfigStore.RefuseUserSettingsFolder = true;
    }

    [OneTimeTearDown]
    public void PutSettingsBack()
    {
        MachineConfigStore.RefuseUserSettingsFolder = false;
        MachineConfigStore.RootForThisProcess = null;
        MachineBase.NoBatteryInThisProcess = false;
        string parent = Path.Combine(Path.GetTempPath(), "RetroCorePhoneBookTests");
        if (Directory.Exists(parent))
        {
            Directory.Delete(parent, true);
        }
    }

    /// <summary>
    /// A phone book saved in the setup in use is in the PC/XT's phone book after machine.create.
    /// </summary>
    [Test]
    public void ASavedPhoneBook_IsInTheMachineItBuilds()
    {
        _ = _pins;
        RecordingSink sink = new RecordingSink();
        MachineConfigStore store = new MachineConfigStore(_root);
        MachineStartSettings start = new MachineStartSettings(new RetroCore.Abstractions.Printing.PrinterSettingsKeeper(),
            new RetroCore.Abstractions.Controllers.ControllerSettingsKeeper())
        {
            Store = store,
        };
        CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
        {
            OutputSink = sink,
            Prompter = new ScriptedPrompter(),
            ExtraServices = new object[] { start },
        });
        MachineCatalogueEntry? entry = boot.Catalogue.FindById("pcxt");
        Assert.That(entry, Is.Not.Null);
        MachineConfigKey key = MachineStartSettings.KeyFor(entry!);

        store.Setups.EnsureSetups(key);
        store.SetMachineOptions(key, new Dictionary<string, string>
        {
            ["modem-phonebook"] = "5551234=127.0.0.1:2323",
        });
        Assert.That(store.SaveSetup(key, out string? problem), Is.True, problem);

        try
        {
            Run(boot, sink, "machine.create pcxt");
            PcFamilyMachineBase? machine = boot.Session.Current as PcFamilyMachineBase;
            Assert.That(machine, Is.Not.Null);
            Assert.That(machine!.ModemPhoneBook.TryLookup("555-1234", out string host, out int port), Is.True, "the saved entry is in the machine's phone book");
            Assert.That(host + ":" + port, Is.EqualTo("127.0.0.1:2323"));
        }
        finally
        {
            if (boot.Session.IsAttached) boot.Dispatcher.InvokeText("machine.stop", boot.Context);
            start.LetGo();
        }
    }

    /// <summary>
    /// A console set to plain <c>modem</c> with console.attach gets the machine's phone book, so
    /// a listed number dialled through it calls the listed host and port, as the machine's own
    /// serial modems do.
    /// </summary>
    [Test]
    public void AModemConsole_GetsTheMachinesPhoneBook()
    {
        _ = _pins;
        RecordingSink sink = new RecordingSink();
        MachineConfigStore store = new MachineConfigStore(_root);
        MachineStartSettings start = new MachineStartSettings(new RetroCore.Abstractions.Printing.PrinterSettingsKeeper(),
            new RetroCore.Abstractions.Controllers.ControllerSettingsKeeper())
        {
            Store = store,
        };
        CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
        {
            OutputSink = sink,
            Prompter = new ScriptedPrompter(),
            ExtraServices = new object[] { start },
        });
        // The host's console wiring, as retrocore-cli's Program.cs does it on every attach.
        RetroCore.Hosting.Machines.Console.ConsoleAutoAttach consoleAttach = new RetroCore.Hosting.Machines.Console.ConsoleAutoAttach();
        boot.Session.OnAttached += (m, e) => consoleAttach.OnMachineAttached(m);
        try
        {
            // A serial card in a free slot (the PC/XT's default card list has none).
            Run(boot, sink, "machine.start pcxt --args \"--isa7=serial\"");
            Run(boot, sink, "machine.pause");
            PcFamilyMachineBase machine = (PcFamilyMachineBase)boot.Session.Current!;
            // The builder the host gives the machine (ConsoleAutoAttach): every console the host
            // connects by its text (console.attach, a saved port, a tty setting) is built by it.
            RetroCore.Machines.Base.Console.CharacterDeviceManager.ConsoleTransportBuilder? builder = machine.CharacterDevices.TransportBuilder;
            Assert.That(builder, Is.Not.Null, "the host gave the machine its transport builder");
            RetroCore.Transports.Modem.HayesModemTransport? modem = builder!("modem") as RetroCore.Transports.Modem.HayesModemTransport;
            Assert.That(modem, Is.Not.Null, "\"modem\" builds a Hayes modem");
            Assert.That(modem!.PhoneBook, Is.SameAs(machine.CharacterDevices.ModemPhoneBook), "the modem console looks numbers up in the machine's phone book");

            // The same through the registry the Serial ports window and saved ports use.
            modem = new RetroCore.Hosting.Machines.Console.ConsoleTransportRegistry().Build("modem", machine.CharacterDevices) as RetroCore.Transports.Modem.HayesModemTransport;
            Assert.That(modem!.PhoneBook, Is.SameAs(machine.CharacterDevices.ModemPhoneBook));
        }
        finally
        {
            if (boot.Session.IsAttached) boot.Dispatcher.InvokeText("machine.stop", boot.Context);
            start.LetGo();
        }
    }

    private static void Run(CliBootstrapResult boot, RecordingSink sink, string line)
    {
        ICommandResult r = boot.Dispatcher.InvokeText(line, boot.Context);
        Assert.That(r.Success, Is.True, line + ": " + (r.ErrorMessage ?? r.Exception?.Message ?? string.Join(" | ", sink.Errors)));
    }
}
