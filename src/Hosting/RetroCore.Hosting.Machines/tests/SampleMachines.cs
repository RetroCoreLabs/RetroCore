//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;

namespace RetroCore.Hosting.Machines.Tests.Samples
{
    /// <summary>Fake machine class used to exercise catalogue scanning — decorated but doesn't extend MachineBase (the scanner filters by attribute, not base type).</summary>
    [Machine(
        FolderName = "FakeZ80",
        WindowTitle = "Fake Z80",
        ScreenWidth = 320, ScreenHeight = 200,
        Id = "fakez80",
        DisplayName = "Fake Z80 Machine",
        Family = "Z80",
        Vendor = "Fictional Hardware Corp.",
        Description = "Fake Z80 machine used only by the catalogue tests.",
        DefaultStartupScript = "scripts/fakez80.ini",
        Tags = new[] { "fake", "micro", "z80" })]
    public sealed class FakeZ80Machine
    {
        /// <summary>Parameterless ctor — matches the scanner's expectations.</summary>
        public FakeZ80Machine() { }
    }

    /// <summary>Second fake machine for multi-entry tests.</summary>
    [Machine(
        FolderName = "Fake6502",
        WindowTitle = "Fake 6502",
        Id = "fake6502",
        DisplayName = "Fake 6502 Machine",
        Family = "6502",
        Vendor = "Fictional Hardware Corp.")]
    public sealed class Fake6502Machine
    {
        /// <summary>Parameterless ctor.</summary>
        public Fake6502Machine() { }
    }

    /// <summary>A class that should be ignored — no <c>[Machine]</c> attribute.</summary>
    public sealed class NotAMachine
    {
        /// <summary>Parameterless ctor.</summary>
        public NotAMachine() { }
    }

    /// <summary>Decorated with <c>[Machine]</c> but abstract — the scanner must skip it.</summary>
    [Machine(Id = "fakeabstract", DisplayName = "Fake abstract machine")]
    public abstract class FakeAbstractMachine
    {
    }

    /// <summary>Decorated machine whose <see cref="MachineAttribute.Id"/> is blank — falls back to <see cref="MachineAttribute.FolderName"/>.</summary>
    [Machine(FolderName = "FallbackId", WindowTitle = "Fallback Id Machine")]
    public sealed class FakeFallbackIdMachine
    {
        /// <summary>Parameterless ctor.</summary>
        public FakeFallbackIdMachine() { }
    }
}
