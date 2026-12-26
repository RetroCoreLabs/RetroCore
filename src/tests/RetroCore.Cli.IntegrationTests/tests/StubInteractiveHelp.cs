//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;

namespace RetroCore.Cli.IntegrationTests;

/// <summary>Observable <see cref="IInteractiveHelp"/> used to assert routing.</summary>
internal sealed class StubInteractiveHelp : IInteractiveHelp
{
    public bool IsAvailable { get; set; } = true;
    public int OverviewCalls;
    public int DetailCalls;
    public ICommandDescriptor? LastDetailDescriptor;

    /// <summary>Optional value returned from <see cref="ShowOverview"/>; tests assign it when they want to simulate a user pick.</summary>
    public ICommandDescriptor? NextPick { get; set; }

    public ICommandDescriptor? ShowOverview()
    {
        OverviewCalls++;
        return NextPick;
    }

    public void ShowCommand(ICommandDescriptor descriptor)
    {
        DetailCalls++;
        LastDetailDescriptor = descriptor;
    }
}
