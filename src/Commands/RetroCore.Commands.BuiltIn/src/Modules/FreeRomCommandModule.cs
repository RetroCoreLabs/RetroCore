//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

using RetroCore.Abstractions.Machines;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base;
using RetroCore.Media.Catalogue;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// The command that fetches a free ROM for a machine: <c>machine.rom.download</c>.
    /// </summary>
    [CommandModule(Name = "machine.rom", Category = CommandCategories.Machine, Description = "Free ROM files for the attached machine.")]
    public sealed class FreeRomCommandModule
    {
        private readonly IMachineSession _session;

        private readonly FreeRomDownloader _downloader;

        /// <summary>
        /// Creates the module.
        /// </summary>
        /// <param name="session">
        /// The host's machine session.
        /// </param>
        /// <param name="downloader">
        /// What fetches and stores the files.
        /// </param>
        public FreeRomCommandModule(IMachineSession session, FreeRomDownloader downloader)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        }

        /// <summary>
        /// Fetches the free ROM files for what the attached machine misses, or for one slot.
        /// </summary>
        /// <param name="slot">
        /// The slot to fill; empty for every missing one.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("machine.rom.download", Category = CommandCategories.Media, Description = "Fetch the free ROM files known for the attached machine's missing ROMs, or for one slot: machine.rom.download <slot>.")]
        public void Download(
            [Arg(Name = "slot", Description = "Slot to fill. Omit for every missing ROM.", Required = false)] string slot,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not MachineBase machine)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' or 'machine.create <id>' first.");
                return;
            }

            Type type = machine.GetType();
            IReadOnlyList<MachineFreeRomAttribute> files;
            if (string.IsNullOrWhiteSpace(slot))
            {
                files = FreeRoms.ForMissing(type, machine.RomReport);
                if (files.Count == 0)
                {
                    ctx.Output.WriteLine(machine.HasMissingRequiredRoms
                        ? "No free file is known for every ROM this machine misses."
                        : "This machine misses no required ROM.");
                    ListKnown(type, ctx);
                    return;
                }
            }
            else
            {
                files = FreeRoms.ForSlot(type, slot);
                if (files.Count == 0)
                {
                    ctx.Output.WriteError("No free file is known for a slot named '" + slot + "' of this machine.");
                    ListKnown(type, ctx);
                    return;
                }
            }

            IReadOnlyList<string> paths;
            try
            {
                paths = _downloader.Download(type, files);
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or TaskCanceledException
                or InvalidOperationException or UnauthorizedAccessException or InvalidDataException)
            {
                ctx.Output.WriteError("The free ROM was not fetched: " + ex.Message);
                return;
            }

            for (int i = 0; i < files.Count; i++)
            {
                ctx.Output.WriteLine(files[i].Slot + ": " + files[i].Name + ", " + files[i].License + ", " + files[i].ProjectUrl);
                ctx.Output.WriteLine("  " + paths[i]);
            }
            ctx.Output.WriteLine("The machine uses " + (files.Count == 1 ? "it" : "them")
                + " from its next start: machine.stop, then machine.start " + _session.CurrentEntry?.Id);
        }

        private static void ListKnown(Type type, ICommandContext ctx)
        {
            IReadOnlyList<MachineFreeRomAttribute> known = MachineFreeRomAttribute.ForMachine(type);
            for (int i = 0; i < known.Count; i++)
            {
                ctx.Output.WriteLine("Free file known: machine.rom.download " + known[i].Slot + "  (" + known[i].Name + ", " + known[i].License + ")");
            }
        }
    }
}
