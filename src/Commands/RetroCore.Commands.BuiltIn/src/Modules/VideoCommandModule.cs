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
    /// Category-level <c>video.*</c> commands — polymorphic against every
    /// <see cref="IDisplayChip"/> on the attached machine's bus. Surfaces the
    /// rich <see cref="DisplayCapabilities"/> + <see cref="DisplayStatistics"/>
    /// that the legacy Avalonia chip inspector exposed (resolution, color
    /// depth, refresh rate, current video mode, frame count, FPS, dropped
    /// frames, last frame time). The <c>RequireCapabilities</c> gate keeps
    /// the module invisible on machines without any display chip; one
    /// implementation serves VIC-II, MC6845, MC6847, RBV, bwtwo, cgsix
    /// alike.
    /// </summary>
    /// <remarks>
    /// Companion to the existing host-side
    /// <see cref="DisplayCommandModule"/> (which manages the OS window via
    /// <c>display.open</c> / <c>display.close</c> / <c>display.status</c>).
    /// This module reads chip-side state — both modules coexist because
    /// "the host's display window" and "the emulated machine's display chip"
    /// are different concerns.
    /// </remarks>
    [CommandModule(
        Name = "video",
        Category = CommandCategories.ScreenAndSound,
        Description = "Category-level commands for display chips (IDisplayChip) — capabilities, current video mode, frame statistics.",
        RequireCapabilities = new[] { "chip:IDisplayChip" })]
    public sealed class VideoCommandModule
    {
        /// <summary>Parameterless ctor — chip access happens per-command via <see cref="IMachineAttachmentInfo"/>.</summary>
        public VideoCommandModule() { }

        /// <summary>List every display chip on the attached machine.</summary>
        /// <param name="ctx">Context.</param>
        [Command("video.list", Description = "List every display chip on the attached machine — name, type, resolution, color depth, refresh rate, video mode.")]
        public void List(ICommandContext ctx)
        {
            IReadOnlyList<IDisplayChip> chips = GetDisplayChips(ctx);
            if (chips.Count == 0) { ctx.Output.WriteLine("No display chips on the attached machine."); return; }

            TableModel table = new TableModel("#", "Name", "Type", "Resolution", "Colors", "Refresh", "Video mode", "Active");
            for (int i = 0; i < chips.Count; i++)
            {
                IDisplayChip c = chips[i];
                DisplayCapabilities caps = c.Capabilities;
                string name = DisplayName(c, caps);
                string type = caps.Type.ToString();
                string resolution = caps.Width > 0 && caps.Height > 0
                    ? caps.Width.ToString(CultureInfo.InvariantCulture) + "×" + caps.Height.ToString(CultureInfo.InvariantCulture)
                    : "—";
                string colors = caps.ColorDepth > 0 ? caps.ColorDepth.ToString(CultureInfo.InvariantCulture) : "—";
                string refresh = caps.RefreshRate > 0
                    ? caps.RefreshRate.ToString("0.##", CultureInfo.InvariantCulture) + " Hz"
                    : "—";
                string mode = string.IsNullOrEmpty(caps.VideoMode) ? "—" : caps.VideoMode;
                table.AddRow(
                    (i + 1).ToString(CultureInfo.InvariantCulture),
                    name, type, resolution, colors, refresh, mode,
                    caps.IsActive ? "yes" : "no");
            }
            ctx.Output.WriteTable(table);
        }

        // NOTE: the old per-chip `video.info` and `video.stats` commands were
        // merged into the single comprehensive `display.info` (DisplayCommandModule)
        // so all display detail — resolution, colours, refresh, video mode, live
        // measured FPS, frame counts — is in ONE command. `video.list` (below) stays
        // as the multi-chip overview for machines with several displays.

        /// <summary>Activate or deactivate a display chip — useful for machines with multiple displays (C128 VDC).</summary>
        /// <param name="name">Chip name or #.</param>
        /// <param name="active">New active state (default true).</param>
        /// <param name="ctx">Context.</param>
        [Command("video.activate", Description = "Mark a display chip active or inactive (machines with multiple displays select via this flag).")]
        public void Activate(
            [Arg(Name = "name", Description = "Chip name or #.")] string name,
            [Arg(Name = "active", Description = "true/false. Defaults to true when omitted.", Required = false)] bool? active,
            ICommandContext ctx)
        {
            IDisplayChip? chip = ResolveOrDefault(ctx, name);
            if (chip == null) return;
            bool desired = active ?? true;
            chip.SetActive(desired);
            ctx.Output.WriteLine(DisplayName(chip, chip.Capabilities) + ": active = " + (desired ? "yes" : "no"));
        }

        // ─── helpers ───────────────────────────────────────────────────

        private static IReadOnlyList<IDisplayChip> GetDisplayChips(ICommandContext ctx)
        {
            IMachineAttachmentInfo? attach = ctx.Services?.GetService(typeof(IMachineAttachmentInfo)) as IMachineAttachmentInfo;
            if (attach == null) return Array.Empty<IDisplayChip>();
            return attach.GetChips<IDisplayChip>();
        }

        private static string DisplayName(IDisplayChip chip, DisplayCapabilities caps)
        {
            if (!string.IsNullOrEmpty(caps.DisplayName)) return caps.DisplayName;
            ChipAttribute? attr = (ChipAttribute?)Attribute.GetCustomAttribute(chip.GetType(), typeof(ChipAttribute));
            return attr?.Name ?? chip.GetType().Name;
        }

        private static IDisplayChip? ResolveChip(ICommandContext ctx, string name)
        {
            IReadOnlyList<IDisplayChip> chips = GetDisplayChips(ctx);

            // Numeric ID — # column on video.list.
            if (int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx))
            {
                if (idx >= 1 && idx <= chips.Count) return chips[idx - 1];
            }

            for (int i = 0; i < chips.Count; i++)
            {
                IDisplayChip c = chips[i];
                if (string.Equals(DisplayName(c, c.Capabilities), name, StringComparison.OrdinalIgnoreCase)) return c;
                if (string.Equals(c.GetType().Name, name, StringComparison.OrdinalIgnoreCase)) return c;
            }
            ctx.Output.WriteError("No display chip named '" + name + "'. Use video.list to see available chips.");
            return null;
        }

        private static IDisplayChip? ResolveOrDefault(ICommandContext ctx, string? name)
        {
            if (!string.IsNullOrWhiteSpace(name)) return ResolveChip(ctx, name);
            IReadOnlyList<IDisplayChip> chips = GetDisplayChips(ctx);
            if (chips.Count == 0)
            {
                ctx.Output.WriteError("No display chips on the attached machine.");
                return null;
            }
            return chips[0];
        }
    }
}
