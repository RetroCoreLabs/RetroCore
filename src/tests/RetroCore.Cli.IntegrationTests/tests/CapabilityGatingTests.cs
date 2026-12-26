//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests;

/// <summary>
/// RequireCapabilities is a second activation path (alongside
/// RequireContextType) and was previously untested.
/// </summary>
[TestFixture]
public sealed class CapabilityGatingTests
{
    [Test]
    public void Capability_Gated_Module_Inactive_Without_State_Flag()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("cap.ping");
        Assert.That(r.Success, Is.False);
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.Inactive));
        Assert.That(h.CapGatedModule.CallCount, Is.EqualTo(0));
    }

    [Test]
    public void Setting_Capability_Flag_Then_Firing_HostChanged_Activates_Module()
    {
        var h = new IntegrationHarness();
        h.Context.State["advanced-mode"] = true;
        // Capability lookup only happens at activation refresh time; nudge via host change.
        h.Context.SetHost(h.Context.Host);    // no-op host flip triggers ContextChanged

        ICommandResult r = h.Dispatch("cap.ping");
        Assert.That(r.Success, Is.True);
        Assert.That(h.CapGatedModule.CallCount, Is.EqualTo(1));
    }

    [Test]
    public void Removing_Capability_Flag_Deactivates_Module_Again()
    {
        var h = new IntegrationHarness();
        h.Context.State["advanced-mode"] = true;
        h.Context.SetHost(h.Context.Host);
        Assert.That(h.Dispatch("cap.ping").Success, Is.True);

        h.Context.State["advanced-mode"] = false;
        h.Context.SetHost(h.Context.Host);

        ICommandResult r = h.Dispatch("cap.ping");
        Assert.That(r.Success, Is.False);
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.Inactive));
    }
}
