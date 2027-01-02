//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// Category-level <c>sound.*</c> commands — work polymorphically against
    /// every <see cref="ISoundChip"/> on the attached machine's bus. The
    /// <see cref="CommandModuleAttribute.RequireCapabilities"/> gate keeps
    /// the module invisible on machines with no sound chip; one
    /// implementation serves SID, AY-3-8910, POKEY, YM2149, SAA1099 alike
    /// because every sound chip shares the <see cref="SoundChipState"/>
    /// runtime surface and the per-chip <see cref="ChipAttribute"/> metadata
    /// (channel count, noise generator flag, envelope flag).
    /// </summary>
    /// <remarks>
    /// Chip-specific quirks (SID combined-waveforms, POKEY's high-pass
    /// filter, AY-3-8910 envelope shapes) live in a chip-specific
    /// <c>[CommandModule(RequireCapabilities = new[] { "chip:Sid" })]</c>
    /// module in the chip's own NuGet package — this generic module
    /// covers the per-chip-class universal surface.
    /// <para>
    /// Gating uses the host bootstrap's <c>"chip:NAME"</c>
    /// capability tokens (see
    /// <c>RetroCore.Hosting.Machines.Bootstrap.CapabilityTokens</c>);
    /// <c>"chip:ISoundChip"</c> matches any chip implementing
    /// <see cref="ISoundChip"/>.
    /// </para>
    /// </remarks>
    [CommandModule(
        Name = "sound",
        Category = CommandCategories.ScreenAndSound,
        Description = "Generic sound-chip commands (active when the attached machine has any ISoundChip).",
        RequireCapabilities = new[] { "chip:ISoundChip" })]
    public sealed class SoundCommandModule
    {
        /// <summary>Parameterless ctor — chip access happens per-command via <see cref="IMachineAttachmentInfo"/>.</summary>
        public SoundCommandModule() { }

        /// <summary>List every sound chip on the attached machine.</summary>
        /// <param name="ctx">Context.</param>
        [Command("sound.list", Description = "List every sound chip on the attached machine's bus.")]
        public void List(ICommandContext ctx)
        {
            IReadOnlyList<ISoundChip> chips = GetSoundChips(ctx);
            if (chips.Count == 0) { ctx.Output.WriteLine("No sound chips on the attached machine."); return; }

            TableModel table = new TableModel("Name", "Part #", "Channels", "Noise", "Envelope", "Enabled", "Muted", "Volume", "Pan");
            for (int i = 0; i < chips.Count; i++)
            {
                ISoundChip c = chips[i];
                ChipAttribute? attr = (ChipAttribute?)Attribute.GetCustomAttribute(c.GetType(), typeof(ChipAttribute));
                SoundChipState st = c.SoundState;
                string name = attr?.Name ?? c.GetType().Name;
                string part = attr?.PartNumber ?? string.Empty;
                string ch = attr != null ? attr.Channels.ToString(CultureInfo.InvariantCulture) : "?";
                string noise = attr != null && attr.HasNoiseGenerator ? "yes" : "no";
                string env = attr != null && attr.HasEnvelopeGenerator ? "yes" : "no";
                table.AddRow(name, part, ch, noise, env,
                    st.Enabled ? "yes" : "no",
                    st.Muted ? "yes" : "no",
                    st.Volume.ToString("0.00", CultureInfo.InvariantCulture),
                    st.Pan.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture));
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Show full state for one sound chip.</summary>
        /// <param name="name">Chip name (from <c>sound.list</c>). Omit to default to the first sound chip.</param>
        /// <param name="ctx">Context.</param>
        [Command("sound.info", Description = "Show full state for one sound chip (defaults to the first when name is omitted).")]
        public void Info(
            [Arg(Name = "name", Description = "Chip name as it appears in sound.list (optional — defaults to first).", Required = false)] string? name,
            ICommandContext ctx)
        {
            ISoundChip? chip = ResolveOrDefault(ctx, name);
            if (chip == null) return;
            ChipAttribute? attr = (ChipAttribute?)Attribute.GetCustomAttribute(chip.GetType(), typeof(ChipAttribute));
            SoundChipState st = chip.SoundState;

            TableModel table = new TableModel("Property", "Value");
            table.AddRow("Name", attr?.Name ?? chip.GetType().Name);
            table.AddRow("Part number", attr?.PartNumber ?? string.Empty);
            table.AddRow("Manufacturer", attr?.Manufacturer ?? string.Empty);
            table.AddRow("Year", attr == null ? string.Empty : attr.YearIsStated ? attr.Year.ToString(CultureInfo.InvariantCulture) : "(not stated)");
            table.AddRow("Channels", attr != null ? attr.Channels.ToString(CultureInfo.InvariantCulture) : "?");
            table.AddRow("Noise generator", attr != null && attr.HasNoiseGenerator ? "yes" : "no");
            table.AddRow("Envelope generator", attr != null && attr.HasEnvelopeGenerator ? "yes" : "no");
            table.AddRow("Enabled", st.Enabled ? "yes" : "no");
            table.AddRow("Muted", st.Muted ? "yes" : "no");
            table.AddRow("Volume", st.Volume.ToString("0.00", CultureInfo.InvariantCulture));
            table.AddRow("Pan", st.Pan.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture));
            table.AddRow("Sample rate", st.SampleRate.ToString(CultureInfo.InvariantCulture) + " Hz");
            table.AddRow("Mixer attached", st.Mixer != null ? "yes" : "no");
            ctx.Output.WriteTable(table);
        }

        /// <summary>Mute a single sound chip.</summary>
        [Command("sound.mute", Description = "Mute a single sound chip (or all when no name supplied).")]
        public void Mute(
            [Arg(Name = "name", Description = "Chip name (optional — empty = all).", Required = false)] string? name,
            ICommandContext ctx)
        {
            ApplyMute(ctx, name, muted: true);
        }

        /// <summary>Unmute a single sound chip (or all when no name supplied).</summary>
        [Command("sound.unmute", Description = "Unmute a single sound chip (or all when no name supplied).")]
        public void Unmute(
            [Arg(Name = "name", Description = "Chip name (optional — empty = all).", Required = false)] string? name,
            ICommandContext ctx)
        {
            ApplyMute(ctx, name, muted: false);
        }

        /// <summary>Solo a single sound chip — mute every other.</summary>
        [Command("sound.solo", Description = "Solo a single sound chip: keep it audible, mute every other.")]
        public void Solo(
            [Arg(Name = "name", Description = "Chip name to keep audible.")] string name,
            ICommandContext ctx)
        {
            IReadOnlyList<ISoundChip> chips = GetSoundChips(ctx);
            int hits = 0;
            for (int i = 0; i < chips.Count; i++)
            {
                ISoundChip c = chips[i];
                string n = ((ChipAttribute?)Attribute.GetCustomAttribute(c.GetType(), typeof(ChipAttribute)))?.Name ?? c.GetType().Name;
                bool match = string.Equals(n, name, StringComparison.OrdinalIgnoreCase);
                c.SoundState.Muted = !match;
                if (match) hits++;
            }
            if (hits == 0) ctx.Output.WriteError("No sound chip named '" + name + "'.");
            else ctx.Output.WriteLine("Solo: " + name + " audible, " + (chips.Count - hits).ToString(CultureInfo.InvariantCulture) + " other(s) muted.");
        }

        /// <summary>Set per-chip volume in <c>[0.0, 1.0]</c>.</summary>
        [Command("sound.volume", Description = "Set per-chip volume in [0.0, 1.0].")]
        public void Volume(
            [Arg(Name = "name", Description = "Chip name.")] string name,
            [Arg(Name = "value", Description = "Volume in 0.0..1.0.")] double value,
            ICommandContext ctx)
        {
            ISoundChip? chip = ResolveChip(ctx, name);
            if (chip == null) return;
            chip.SoundState.Volume = (float)value;
            ctx.Output.WriteLine(name + ": volume = " + chip.SoundState.Volume.ToString("0.00", CultureInfo.InvariantCulture));
        }

        /// <summary>Set per-chip pan in <c>[-1.0, +1.0]</c>.</summary>
        [Command("sound.pan", Description = "Set per-chip stereo pan in [-1.0, +1.0]. -1 = left, 0 = centre, +1 = right.")]
        public void Pan(
            [Arg(Name = "name", Description = "Chip name.")] string name,
            [Arg(Name = "value", Description = "Pan in -1.0..+1.0.")] double value,
            ICommandContext ctx)
        {
            ISoundChip? chip = ResolveChip(ctx, name);
            if (chip == null) return;
            chip.SoundState.Pan = (float)value;
            ctx.Output.WriteLine(name + ": pan = " + chip.SoundState.Pan.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture));
        }

        /// <summary>Show the attached machine's <see cref="ISoundMixer"/> statistics — buffer health, sync quality, signal levels.</summary>
        /// <param name="ctx">Context.</param>
        [Command("sound.mixer",
            Description = "Show audio-mixer statistics: peak / RMS level, clipped samples, buffer fill, sync quality, underruns, latency. Same surface the legacy Avalonia SoundMixerWindow exposed.")]
        public void Mixer(ICommandContext ctx)
        {
            // The bootstrap registers a Func<ISoundMixer?> that returns the
            // attached machine's mixer (found by reflection on the machine
            // class — Dragon32Machine.Mixer is the canonical example).
            Func<ISoundMixer?>? accessor = ctx.Services?.GetService(typeof(Func<ISoundMixer?>)) as Func<ISoundMixer?>;
            ISoundMixer? mixer = accessor?.Invoke();
            if (mixer == null)
            {
                ctx.Output.WriteError("No sound mixer on the attached machine (the machine has no ISoundMixer-typed property or field).");
                return;
            }

            // Mixer-level identity.
            TableModel identity = new TableModel("Property", "Value");
            identity.AddRow("Type", mixer.GetType().Name);
            identity.AddRow("Sample rate", mixer.SampleRate.ToString("N0", CultureInfo.InvariantCulture) + " Hz");
            ctx.Output.WriteTable(identity);

            // Stats — cast the same mixer to IAudioStatistics. SoundMixer
            // implements both interfaces; if a custom mixer doesn't, we
            // report the gap rather than crash.
            if (mixer is not IAudioStatistics stats)
            {
                ctx.Output.WriteLine("(this mixer does not implement IAudioStatistics — no buffer / level metrics available)");
                return;
            }

            TableModel table = new TableModel("Metric", "Value");
            table.AddRow("Peak level", stats.PeakLevel.ToString("0.000", CultureInfo.InvariantCulture));
            table.AddRow("RMS level", stats.RmsLevel.ToString("0.000", CultureInfo.InvariantCulture));
            table.AddRow("Clipped samples", stats.ClippedSamples.ToString("N0", CultureInfo.InvariantCulture));
            table.AddRow("Samples generated", stats.SamplesGenerated.ToString("N0", CultureInfo.InvariantCulture));
            table.AddRow("Samples consumed", stats.SamplesConsumed.ToString("N0", CultureInfo.InvariantCulture));
            table.AddRow("Buffered samples", stats.BufferedSamples.ToString("N0", CultureInfo.InvariantCulture) + " / " + stats.BufferCapacity.ToString("N0", CultureInfo.InvariantCulture));
            double fill = stats.BufferCapacity > 0 ? (100.0 * stats.BufferedSamples / stats.BufferCapacity) : 0.0;
            table.AddRow("Buffer fill", fill.ToString("0.0", CultureInfo.InvariantCulture) + " %");
            table.AddRow("Drift", stats.DriftSamples.ToString("+#,##0;-#,##0;0", CultureInfo.InvariantCulture)
                + " samples  (" + stats.DriftMilliseconds.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + " ms)");
            table.AddRow("Sync quality", (stats.SyncQuality * 100.0).ToString("0.0", CultureInfo.InvariantCulture) + " %");
            table.AddRow("Underruns", stats.UnderrunCount.ToString("N0", CultureInfo.InvariantCulture));
            table.AddRow("Overruns", stats.OverrunCount.ToString("N0", CultureInfo.InvariantCulture));
            table.AddRow("Avg latency", stats.AverageLatencyMs.ToString("0.00", CultureInfo.InvariantCulture) + " ms");
            table.AddRow("Max latency", stats.MaxLatencyMs.ToString("0.00", CultureInfo.InvariantCulture) + " ms");
            table.AddRow("Last update", stats.LastUpdateTime.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture));
            ctx.Output.WriteTable(table);
        }

        // ─── helpers ─────────────────────────────────────────────────

        private static IReadOnlyList<ISoundChip> GetSoundChips(ICommandContext ctx)
        {
            IMachineAttachmentInfo? attach = ctx.Services?.GetService(typeof(IMachineAttachmentInfo)) as IMachineAttachmentInfo;
            if (attach == null) return Array.Empty<ISoundChip>();
            return attach.GetChips<ISoundChip>();
        }

        private static ISoundChip? ResolveChip(ICommandContext ctx, string name)
        {
            IReadOnlyList<ISoundChip> chips = GetSoundChips(ctx);
            for (int i = 0; i < chips.Count; i++)
            {
                ISoundChip c = chips[i];
                ChipAttribute? attr = (ChipAttribute?)Attribute.GetCustomAttribute(c.GetType(), typeof(ChipAttribute));
                string n = attr?.Name ?? c.GetType().Name;
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return c;
                if (string.Equals(c.GetType().Name, name, StringComparison.OrdinalIgnoreCase)) return c;
            }
            ctx.Output.WriteError("No sound chip named '" + name + "'. Use sound.list to see available chips.");
            return null;
        }

        /// <summary>
        /// Resolve by name; when <paramref name="name"/> is empty / null,
        /// default to the first sound chip on the bus (typical case — most
        /// machines have exactly one). Emits an error to the sink when there
        /// are no sound chips at all.
        /// </summary>
        private static ISoundChip? ResolveOrDefault(ICommandContext ctx, string? name)
        {
            if (!string.IsNullOrWhiteSpace(name)) return ResolveChip(ctx, name);
            IReadOnlyList<ISoundChip> chips = GetSoundChips(ctx);
            if (chips.Count == 0)
            {
                ctx.Output.WriteError("No sound chips on the attached machine.");
                return null;
            }
            return chips[0];
        }

        private static void ApplyMute(ICommandContext ctx, string? name, bool muted)
        {
            IReadOnlyList<ISoundChip> chips = GetSoundChips(ctx);
            if (string.IsNullOrWhiteSpace(name))
            {
                for (int i = 0; i < chips.Count; i++) chips[i].SoundState.Muted = muted;
                ctx.Output.WriteLine((muted ? "Muted " : "Unmuted ") + chips.Count.ToString(CultureInfo.InvariantCulture) + " sound chip(s).");
                return;
            }
            ISoundChip? chip = ResolveChip(ctx, name);
            if (chip == null) return;
            chip.SoundState.Muted = muted;
            ctx.Output.WriteLine(name + ": " + (muted ? "muted" : "unmuted"));
        }
    }
}
