//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.AppleI;
using RetroCore.Machines.AppleII;
using RetroCore.Machines.Dragon;
using RetroCore.Machines.Tiki100;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// Real-machine validation of the chip-browser + sound + capability-token
/// pipeline. Loads each of Tiki-100 / Dragon 32 / Apple I / Apple II
/// through the full <see cref="CliIntegrationBootstrap"/> stack and
/// asserts what
/// <see cref="IMachineAttachmentInfo"/> + the published capability
/// tokens + <c>chip.list</c> + <c>sound.list</c> see — against the
/// known hardware of each machine.
/// </summary>
/// <remarks>
/// <para>
/// These tests catch what the synthetic fakes don't: bus-walk gaps
/// (when the snapshot doesn't see chips attached via
/// <c>AttachMemoryDevice</c> / 8-bit <c>AttachIODevice</c>), event
/// handler ordering bugs (<c>HostChanged</c> firing before capability
/// tokens publish), and assembly-loading gaps (machine DLL not in the
/// AppDomain so reflection misses it).
/// </para>
/// <para>
/// Per-machine deeper validation (boot to BASIC, ROM signatures, VDG
/// framebuffer canaries) lives in each machine's own test project.
/// This fixture only validates that the framework correctly DISCOVERS
/// what's on the machine's bus.
/// </para>
/// </remarks>
[TestFixture]
[Category("CliIntegration")]
[Category("RealMachine")]
public sealed class RealMachineChipDiscoveryTests
{
    // Pin types so each machine's assembly is loaded by the time
    // CliIntegrationBootstrap.Create scans AppDomain.CurrentDomain.
    private static readonly Type[] _pinned =
    {
        typeof(Tiki100Machine),
        typeof(Dragon32Machine),
        typeof(AppleIMachine),
        typeof(AppleIIPlusMachine),
    };

    private sealed class Harness : IDisposable
    {
        public CliBootstrapResult Boot { get; }
        public RecordingSink Sink { get; }

        public Harness()
        {
            Sink = new RecordingSink();
            Boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = Sink,
                Prompter = new ScriptedPrompter(),
            });
            _ = _pinned;
        }

        public IMachineAttachmentInfo? AttachInfo =>
            Boot.Context.Services.GetService(typeof(IMachineAttachmentInfo)) as IMachineAttachmentInfo;

        public ICommandResult Dispatch(string line) => Boot.Dispatcher.InvokeText(line, Boot.Context);

        public void Start(string id)
        {
            RequireRoms(id);
            Sink.Clear();
            ICommandResult r = Dispatch("machine.start " + id);
            Assert.That(r.Success, Is.True, "machine.start " + id + " failed: " + string.Join(" | ", Sink.Errors));
        }

        public void Dispose()
        {
            if (Boot.Session.IsAttached) Dispatch("machine.stop");
        }
    }

    // ─── helpers ────────────────────────────────────────────────────────

    /// <summary>
    /// Fails the test with the standard "ROM not installed" text when a machine about to be
    /// started needs a ROM file that is not in the data folder. Machines that hold no ROM bytes
    /// of their own are listed here; <c>machine.start</c> refuses to start them without the file.
    /// </summary>
    /// <param name="machineId">The machine's catalogue id.</param>
    private static void RequireRoms(string machineId)
    {
        if (machineId == "applei")
        {
            RetroCore.Testing.TestRoms.Require(typeof(AppleIMachine));
        }
        if (machineId == "tiki100")
        {
            RetroCore.Testing.TestRoms.Require(typeof(Tiki100Machine));
        }
        if (machineId == "dragon32")
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
        }
    }

    private static IReadOnlyList<string> ChipNames(IMachineAttachmentInfo info)
    {
        List<string> names = new List<string>();
        for (int i = 0; i < info.AllChips.Count; i++)
        {
            ChipAttribute? a = (ChipAttribute?)Attribute.GetCustomAttribute(info.AllChips[i].GetType(), typeof(ChipAttribute));
            string n = a?.Name ?? info.AllChips[i].GetType().Name;
            names.Add(n);
        }
        return names;
    }

    private static IReadOnlyList<string> ChipTypeNames(IMachineAttachmentInfo info)
    {
        List<string> names = new List<string>();
        for (int i = 0; i < info.AllChips.Count; i++) names.Add(info.AllChips[i].GetType().Name);
        return names;
    }

    private static void AssertContainsAny(IReadOnlyList<string> haystack, string label, params string[] needles)
    {
        for (int i = 0; i < needles.Length; i++)
        {
            for (int j = 0; j < haystack.Count; j++)
            {
                if (haystack[j].Contains(needles[i], StringComparison.OrdinalIgnoreCase)) return;
            }
        }
        Assert.Fail(label + " — expected at least one of [" + string.Join(", ", needles) + "] in [" + string.Join(", ", haystack) + "]");
    }

    // ════════════════════════════════════════════════════════════════════
    // Tiki-100 — Z80, has AY-3-8910 sound chip
    // ════════════════════════════════════════════════════════════════════

    [Test]
    public void Tiki100_attaches_and_publishes_z80_cpu_family_tokens()
    {
        using Harness h = new Harness();
        h.Start("tiki100");

        Assert.That(h.Boot.Session.Current, Is.InstanceOf<Tiki100Machine>());
        IMachineAttachmentInfo info = h.AttachInfo!;

        Assert.That(info.CpuType, Is.Not.Null);
        Assert.That(info.CpuType!.Name, Does.Contain("Z80"));
        Assert.That(info.MachineFamily, Is.EqualTo("Z80"));

        // Capability tokens land in ctx.State BEFORE HostChanged fires —
        // assertion catches the ordering bug.
        Assert.That(h.Boot.Context.State.ContainsKey("family:Z80"), Is.True, "family:Z80 token must publish on attach");
    }

    [Test]
    public void Tiki100_chip_inventory_includes_AY38910_and_publishes_ISoundChip_token()
    {
        using Harness h = new Harness();
        h.Start("tiki100");
        IMachineAttachmentInfo info = h.AttachInfo!;

        IReadOnlyList<string> names = ChipNames(info);
        Assert.That(names, Is.Not.Empty, "Tiki100 must have chips on the bus");
        AssertContainsAny(names, "Tiki AY-3-8910 sound chip", "AY-3-8910", "AY38910");

        // The category-interface token is what gates SoundCommandModule —
        // miss it and `sound.list` reports "Module inactive" on a machine
        // that demonstrably has a sound chip.
        Assert.That(h.Boot.Context.State.ContainsKey("chip:ISoundChip"), Is.True,
            "chip:ISoundChip token must publish when AY-3-8910 is on the bus");

        Assert.That(info.GetChips<ISoundChip>(), Is.Not.Empty,
            "IMachineAttachmentInfo.GetChips<ISoundChip>() must surface the AY-3-8910");
    }

    [Test]
    public void Tiki100_sound_list_is_active_and_emits_table()
    {
        using Harness h = new Harness();
        h.Start("tiki100");

        h.Sink.Clear();
        ICommandResult r = h.Dispatch("sound.list");
        Assert.That(r.Success, Is.True, "sound.list must succeed on Tiki100: " + string.Join(" | ", h.Sink.Errors));
        Assert.That(r.Kind, Is.Not.EqualTo(CommandResultKind.Inactive),
            "sound module must be ACTIVE on Tiki100 — capability gating bug if Inactive");
        Assert.That(h.Sink.TableCount, Is.GreaterThanOrEqualTo(1), "sound.list must produce a chip-list table");
    }

    [Test]
    public void Tiki100_AY38910_chip_metadata_declares_three_channels_noise_envelope()
    {
        // The AY-3-8910 is a 3-channel PSG with noise and envelope generators.
        // sound.list shows these columns straight from [Chip] metadata; missing
        // any of them (forgot Channels=3 / HasNoiseGenerator/HasEnvelopeGenerator
        // on the attribute) renders "0 / no / no" — visibly broken.
        using Harness h = new Harness();
        h.Start("tiki100");

        IMachineAttachmentInfo info = h.AttachInfo!;
        IReadOnlyList<ISoundChip> sounds = info.GetChips<ISoundChip>();
        Assert.That(sounds, Is.Not.Empty);

        ISoundChip ay = sounds[0];
        ChipAttribute? attr = (ChipAttribute?)Attribute.GetCustomAttribute(ay.GetType(), typeof(ChipAttribute));
        Assert.That(attr, Is.Not.Null, "AY-3-8910 must carry a [Chip] attribute");
        Assert.That(attr!.Name, Is.EqualTo("AY-3-8910"));
        Assert.That(attr.Channels, Is.EqualTo(3), "[Chip].Channels must be 3 — fixes sound.list 0/no/no regression");
        Assert.That(attr.HasNoiseGenerator, Is.True, "[Chip].HasNoiseGenerator must be set");
        Assert.That(attr.HasEnvelopeGenerator, Is.True, "[Chip].HasEnvelopeGenerator must be set");
    }

    [Test]
    public void Tiki100_sound_info_with_no_name_defaults_to_first_chip()
    {
        using Harness h = new Harness();
        h.Start("tiki100");

        h.Sink.Clear();
        ICommandResult r = h.Dispatch("sound.info");
        Assert.That(r.Success, Is.True, "sound.info with no name must default to the first sound chip");
        Assert.That(h.Sink.Errors, Is.Empty);
        Assert.That(h.Sink.TableCount, Is.GreaterThanOrEqualTo(1), "sound.info must emit a property table");
    }

    [Test]
    public void Tiki100_chip_list_emits_table_with_multiple_chips()
    {
        using Harness h = new Harness();
        h.Start("tiki100");

        h.Sink.Clear();
        ICommandResult r = h.Dispatch("chip.list");
        Assert.That(r.Success, Is.True);
        Assert.That(h.Sink.TableCount, Is.GreaterThanOrEqualTo(1));
    }

    // ════════════════════════════════════════════════════════════════════
    // Dragon 32 — MC6809, NO sound chip (uses DAC/PIA voice)
    // ════════════════════════════════════════════════════════════════════

    [Test]
    public void Dragon32_attaches_and_publishes_6809_cpu_family_tokens()
    {
        using Harness h = new Harness();
        h.Start("dragon32");

        Assert.That(h.Boot.Session.Current, Is.InstanceOf<Dragon32Machine>());
        IMachineAttachmentInfo info = h.AttachInfo!;

        Assert.That(info.CpuType, Is.Not.Null);
        Assert.That(info.CpuType!.Name, Does.Contain("MC6809").Or.Contain("Cpu6809"));
        Assert.That(info.MachineFamily, Is.EqualTo("MC6809"));
        Assert.That(h.Boot.Context.State.ContainsKey("family:MC6809"), Is.True);
    }

    [Test]
    public void Dragon32_chip_inventory_includes_known_chips_and_is_not_empty()
    {
        using Harness h = new Harness();
        h.Start("dragon32");
        IMachineAttachmentInfo info = h.AttachInfo!;

        // This is the bug the synthetic tests missed: Dragon's chips are
        // attached via AttachMemoryDevice / AttachIODevice and don't
        // show up via GetScheduledChips. The bus-walk must include
        // GetMemoryDevices and GetIODevices for them to be visible.
        Assert.That(info.AllChips.Count, Is.GreaterThan(0),
            "Dragon32 chip-list was empty — bus-walk regression");

        IReadOnlyList<string> typeNames = ChipTypeNames(info);
        // Dragon 32 hardware: MC6847 VDG, MC6883 SAM, MC6821 PIA × 2.
        AssertContainsAny(typeNames, "MC6847 VDG", "MC6847", "VDG");
        AssertContainsAny(typeNames, "MC6883 SAM", "MC6883", "SAM");
        AssertContainsAny(typeNames, "MC6821 PIA", "MC6821", "PIA");
    }

    [Test]
    public void Dragon32_sound_list_is_active_via_DragonSoundChip()
    {
        using Harness h = new Harness();
        h.Start("dragon32");

        // Dragon plays audio through a 6-bit DAC + 1-bit output driven
        // by PIA1, wrapped in DragonSoundChip : IChip, ISoundChip and
        // registered via _bus.RegisterDevice(_sound). The category gate
        // chip:ISoundChip MUST activate on Dragon32 so the user can
        // mute / volume-control / inspect the audio output.
        Assert.That(h.Boot.Context.State.ContainsKey("chip:ISoundChip"), Is.True,
            "chip:ISoundChip token must be published on Dragon32 (DragonSoundChip implements ISoundChip)");

        ICommandResult r = h.Dispatch("sound.list");
        Assert.That(r.Kind, Is.Not.EqualTo(CommandResultKind.Inactive),
            "sound module must be ACTIVE on Dragon32");
        Assert.That(r.Success, Is.True);
    }

    // ════════════════════════════════════════════════════════════════════
    // Apple I — 6502, NCR Display + ACIA-like keyboard latch
    // ════════════════════════════════════════════════════════════════════

    [Test]
    public void AppleI_attaches_and_publishes_6502_cpu_tokens()
    {
        using Harness h = new Harness();
        h.Start("applei");

        Assert.That(h.Boot.Session.Current, Is.InstanceOf<AppleIMachine>());
        IMachineAttachmentInfo info = h.AttachInfo!;

        Assert.That(info.CpuType, Is.Not.Null);
        Assert.That(info.CpuType!.Name, Does.Contain("6502"));
        Assert.That(info.MachineFamily, Is.EqualTo("6502"));
        Assert.That(h.Boot.Context.State.ContainsKey("family:6502"), Is.True);
    }

    [Test]
    public void AppleI_chip_inventory_is_not_empty()
    {
        using Harness h = new Harness();
        h.Start("applei");
        IMachineAttachmentInfo info = h.AttachInfo!;

        Assert.That(info.AllChips.Count, Is.GreaterThan(0),
            "AppleI chip-list was empty — bus-walk regression");
    }

    [Test]
    public void AppleI_sound_list_is_inactive()
    {
        using Harness h = new Harness();
        h.Start("applei");

        Assert.That(h.Boot.Context.State.ContainsKey("chip:ISoundChip"), Is.False);
        ICommandResult r = h.Dispatch("sound.list");
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.Inactive));
    }

    // ════════════════════════════════════════════════════════════════════
    // Apple II — 6502, Speaker (no ISoundChip), DiskII, LanguageCard
    // ════════════════════════════════════════════════════════════════════

    [Test]
    public void AppleII_attaches_and_publishes_6502_cpu_tokens()
    {
        using Harness h = new Harness();
        h.Start("appleiiplus");

        Assert.That(h.Boot.Session.Current, Is.InstanceOf<AppleIIPlusMachine>());
        IMachineAttachmentInfo info = h.AttachInfo!;

        Assert.That(info.CpuType, Is.Not.Null);
        Assert.That(info.CpuType!.Name, Does.Contain("6502"));
        Assert.That(info.MachineFamily, Is.EqualTo("6502"));
    }

    [Test]
    public void AppleII_chip_inventory_is_not_empty()
    {
        using Harness h = new Harness();
        h.Start("appleiiplus");
        IMachineAttachmentInfo info = h.AttachInfo!;

        Assert.That(info.AllChips.Count, Is.GreaterThan(0),
            "AppleII chip-list was empty — bus-walk regression");
    }

    // ════════════════════════════════════════════════════════════════════
    // Cross-machine sanity — switching detaches old capabilities
    // ════════════════════════════════════════════════════════════════════

    [Test]
    public void Switching_Tiki100_to_AppleII_clears_chip_ISoundChip_token()
    {
        using Harness h = new Harness();
        h.Start("tiki100");
        Assert.That(h.Boot.Context.State.ContainsKey("chip:ISoundChip"), Is.True);

        h.Dispatch("machine.stop");
        h.Start("appleiiplus");

        Assert.That(h.Boot.Context.State.ContainsKey("chip:ISoundChip"), Is.False,
            "previous machine's chip:ISoundChip token must clear on detach + new attach (AppleII has no ISoundChip)");
        Assert.That(h.Boot.Context.State.ContainsKey("family:6502"), Is.True);
        Assert.That(h.Boot.Context.State.ContainsKey("family:Z80"), Is.False,
            "previous machine's family token must clear on switch");
    }

    [Test]
    public void Switching_Tiki100_to_Dragon32_keeps_chip_ISoundChip_token_but_swaps_family()
    {
        using Harness h = new Harness();
        h.Start("tiki100");
        Assert.That(h.Boot.Context.State.ContainsKey("chip:ISoundChip"), Is.True);
        Assert.That(h.Boot.Context.State.ContainsKey("family:Z80"), Is.True);

        h.Dispatch("machine.stop");
        h.Start("dragon32");

        // Both machines implement ISoundChip — the token stays, but the
        // CHIP behind it is different. Family swaps.
        Assert.That(h.Boot.Context.State.ContainsKey("chip:ISoundChip"), Is.True,
            "Dragon32 also has an ISoundChip (DragonSoundChip) so the token stays");
        Assert.That(h.Boot.Context.State.ContainsKey("family:MC6809"), Is.True);
        Assert.That(h.Boot.Context.State.ContainsKey("family:Z80"), Is.False,
            "previous machine's family token must clear on switch");
    }

    [Test]
    public void Detach_clears_all_owned_capability_tokens()
    {
        using Harness h = new Harness();
        h.Start("tiki100");
        Assert.That(h.Boot.Context.State.ContainsKey("chip:ISoundChip"), Is.True);

        h.Dispatch("machine.stop");

        // Every chip:* / cpu:* / family:* / machine:* key must be gone.
        foreach (string key in h.Boot.Context.State.Keys)
        {
            bool owned = key.StartsWith("chip:", StringComparison.Ordinal)
                || key.StartsWith("chip-part:", StringComparison.Ordinal)
                || key.StartsWith("cpu:", StringComparison.Ordinal)
                || key.StartsWith("family:", StringComparison.Ordinal)
                || key.StartsWith("machine:", StringComparison.Ordinal);
            Assert.That(owned, Is.False, "capability token leaked after detach: " + key);
        }
    }
}
