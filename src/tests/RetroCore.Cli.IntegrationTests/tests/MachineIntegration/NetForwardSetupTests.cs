//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Machines.Base;
using RetroCore.Machines.RiscV;

using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// The port forwards of the built-in NAT saved with a machine's setup (<c>net-forward</c>, the
/// table of the settings window) are listening when retrocore-cli starts the machine, and again
/// when it starts it a second time; <c>net.forward list</c> shows them. The same start path as the
/// desktop app (the saved options are applied by the shared start code).
/// </summary>
[TestFixture]
[Category("CliIntegration")]
[NonParallelizable]
public sealed class NetForwardSetupTests
{
    // Pin the machine type so its assembly is loaded when the bootstrap scans for machines.
    private static readonly Type[] _pins = { typeof(RiscV32BareMachine) };

    private string _root = string.Empty;

    [OneTimeSetUp]
    public void KeepOutOfTheUserSettings()
    {
        MachineBase.NoBatteryInThisProcess = true;
        _root = Path.Combine(Path.GetTempPath(), "RetroCoreNetForwardTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        MachineConfigStore.RootForThisProcess = _root;
        MachineConfigStore.RefuseUserSettingsFolder = true;
        // retrocore-cli registers the NAT at start (Program.cs); the bootstrap alone does not.
        RetroIO.Network.Nat.NatEthernetBackend.RegisterFactory();
    }

    [OneTimeTearDown]
    public void PutSettingsBack()
    {
        MachineConfigStore.RefuseUserSettingsFolder = false;
        MachineConfigStore.RootForThisProcess = null;
        MachineBase.NoBatteryInThisProcess = false;
        string parent = Path.Combine(Path.GetTempPath(), "RetroCoreNetForwardTests");
        if (Directory.Exists(parent))
        {
            Directory.Delete(parent, true);
        }
    }

    /// <summary>
    /// A forward saved in the setup in use listens after machine.start, after machine.stop and
    /// machine.start again, and net.forward list names it.
    /// </summary>
    [Test]
    public void ASavedForward_ListensEachTimeTheMachineStarts()
    {
        _ = _pins;
        int port = FreePort();
        RecordingSink sink = new RecordingSink();
        MachineConfigStore store = new MachineConfigStore(_root);
        // The saved settings, as retrocore-cli hands them to the command stack (Program.cs).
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
        MachineCatalogueEntry? entry = boot.Catalogue.FindById("riscv32-bare");
        Assert.That(entry, Is.Not.Null);
        MachineConfigKey key = MachineStartSettings.KeyFor(entry!);

        store.Setups.EnsureSetups(key);
        store.SetMachineOptions(key, new Dictionary<string, string>
        {
            ["net"] = "nat",
            ["net-forward"] = "tcp:127.0.0.1:" + port + ":23",
        });
        Assert.That(store.SaveSetup(key, out string? problem), Is.True, problem);
        Assert.That(CanConnect(port), Is.False, "precondition: nothing listens on the port yet");

        try
        {
            Run(boot, sink, "machine.start riscv32-bare");
            Assert.That(WaitUntilConnects(port), Is.True, "the saved forward listens after machine.start");
            Run(boot, sink, "net.forward list");
            Assert.That(sink.AllText, Does.Contain("tcp:127.0.0.1:" + port + ":23"));

            Run(boot, sink, "machine.stop");
            Run(boot, sink, "machine.start riscv32-bare");
            Assert.That(WaitUntilConnects(port), Is.True, "the saved forward listens after the machine is started again");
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

    private static int FreePort()
    {
        TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static bool WaitUntilConnects(int port)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < end)
        {
            if (CanConnect(port)) return true;
            Thread.Sleep(50);
        }
        return CanConnect(port);
    }

    private static bool CanConnect(int port)
    {
        try
        {
            using TcpClient client = new TcpClient();
            return client.ConnectAsync(IPAddress.Loopback, port).Wait(500) && client.Connected;
        }
        catch (AggregateException)
        {
            return false;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}
