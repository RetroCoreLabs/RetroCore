//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests;

[TestFixture]
public sealed class DynamicActivationTests
{
    [Test]
    public void MachineOnly_Module_Inactive_When_Host_Null()
    {
        var h = new IntegrationHarness();
        ICommandResolution r = h.Dispatcher.Resolve("m.status", h.Context);
        Assert.That(r.Descriptor, Is.Not.Null);
        Assert.That(r.IsActive, Is.False);
        Assert.That(r.InactiveReason, Does.Contain("FakeMachine"));
    }

    [Test]
    public void Dispatching_Inactive_Module_Returns_Inactive_Result()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("m.status");
        Assert.That(r.Success, Is.False);
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.Inactive));
        Assert.That(h.MachineOnlyModule.CallCount, Is.EqualTo(0));
    }

    [Test]
    public void Switching_Host_Activates_MachineOnly_Module()
    {
        var h = new IntegrationHarness();

        // Before: inactive.
        Assert.That(h.Dispatcher.Resolve("m.status", h.Context).IsActive, Is.False);

        // Flip the host.
        ICommandResult attach = h.Dispatch("switch.on");
        Assert.That(attach.Success, Is.True);

        // After: active and invocation succeeds.
        Assert.That(h.Dispatcher.Resolve("m.status", h.Context).IsActive, Is.True);
        ICommandResult status = h.Dispatch("m.status");
        Assert.That(status.Success, Is.True);
        Assert.That(h.MachineOnlyModule.CallCount, Is.EqualTo(1));
    }

    [Test]
    public void Switching_Host_Off_Deactivates_Module_Again()
    {
        var h = new IntegrationHarness();
        h.Dispatch("switch.on");
        Assert.That(h.Dispatch("m.status").Success, Is.True);

        h.Dispatch("switch.off");
        ICommandResult r = h.Dispatch("m.status");
        Assert.That(r.Success, Is.False);
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.Inactive));
    }

    [Test]
    public void Active_Commands_Listing_Reflects_Host_State()
    {
        var h = new IntegrationHarness();

        IReadOnlyList<ICommandDescriptor> before = h.Dispatcher.GetActiveCommands(h.Context);
        Assert.That(ContainsPath(before, "m.status"), Is.False,
            "m.status should be absent from active set when no host attached");

        h.Dispatch("switch.on");
        IReadOnlyList<ICommandDescriptor> after = h.Dispatcher.GetActiveCommands(h.Context);
        Assert.That(ContainsPath(after, "m.status"), Is.True,
            "m.status should appear after host is attached");
    }

    private static bool ContainsPath(IReadOnlyList<ICommandDescriptor> descriptors, string path)
    {
        for (int i = 0; i < descriptors.Count; i++)
        {
            if (string.Equals(descriptors[i].Path, path, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
