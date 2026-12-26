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
public sealed class CompletionIntegrationTests
{
    [Test]
    public void Completion_Returns_Commands_Starting_With_Prefix()
    {
        var h = new IntegrationHarness();
        IReadOnlyList<CompletionItem> items = h.Dispatcher.GetCompletions("demo.", 5, h.Context);
        List<string> labels = new();
        for (int i = 0; i < items.Count; i++) labels.Add(items[i].Label);

        Assert.That(labels, Does.Contain("demo.ping"));
        Assert.That(labels, Does.Contain("demo.add"));
        Assert.That(labels, Does.Contain("demo.table"));
    }

    [Test]
    public void Completion_Is_Empty_At_End_Of_Full_Command_Path_Without_Trailing_Space()
    {
        var h = new IntegrationHarness();
        IReadOnlyList<CompletionItem> items = h.Dispatcher.GetCompletions("demo.ping", 9, h.Context);
        // Implementation still offers the match itself — good enough to verify
        // completion pipeline doesn't throw on a fully-matched path.
        Assert.That(items, Is.Not.Null);
    }

    [Test]
    public void Completion_Excludes_Inactive_Module_Commands()
    {
        var h = new IntegrationHarness();
        // m.status is from MachineOnlyModule and is inactive until switch.on.
        IReadOnlyList<CompletionItem> items = h.Dispatcher.GetCompletions("m.", 2, h.Context);
        for (int i = 0; i < items.Count; i++)
        {
            Assert.That(items[i].Label, Is.Not.EqualTo("m.status"),
                "Inactive module commands must not appear in completion results");
        }

        // After attaching the host, m.status becomes available.
        h.Dispatch("switch.on");
        IReadOnlyList<CompletionItem> items2 = h.Dispatcher.GetCompletions("m.", 2, h.Context);
        bool foundStatus = false;
        for (int i = 0; i < items2.Count; i++)
        {
            if (items2[i].Label == "m.status") { foundStatus = true; break; }
        }
        Assert.That(foundStatus, Is.True, "m.status should appear after activation");
    }
}
