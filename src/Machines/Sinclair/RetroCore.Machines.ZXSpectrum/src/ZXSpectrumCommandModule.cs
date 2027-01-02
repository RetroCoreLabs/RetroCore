//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.ZXSpectrum.Tape;

namespace RetroCore.Machines.ZXSpectrum
{
    /// <summary>
    /// Commands of the ZX Spectrum: save the game as it stands, and work the tape deck.
    /// </summary>
    /// <remarks>
    /// The commands are there only while a ZX Spectrum is the running machine. Loading needs no command of its own: a
    /// file is opened with the file picker, by dropping it on the window or with <c>machine.load</c>.
    /// </remarks>
    [CommandModule(
        Name = "zxspectrum",
        Category = CommandCategories.ThisMachine,
        Description = "ZX Spectrum commands: save a game, work the tape deck (there only while a ZX Spectrum runs).",
        RequireContextType = typeof(ZXSpectrumMachine))]
    public sealed class ZXSpectrumCommandModule
    {
        // Null when the module was made by the scan of the start-up: the running machine is then the host of the
        // command's context (see Machine).
        private readonly IMachineSession? _session;

        /// <summary>
        /// Makes the module for a host that hands over its machine session.
        /// </summary>
        /// <param name="session">
        /// The host's machine session, from which the running machine is taken.
        /// </param>
        public ZXSpectrumCommandModule(IMachineSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        /// <summary>
        /// Makes the module with no session. This is the constructor the start-up of the programs uses.
        /// </summary>
        /// <remarks>
        /// The start-up finds the command modules of the machines by a scan, and the scan takes the constructor without
        /// parameters when there is one. The running machine is then taken from the context of each command
        /// (<see cref="ICommandContext.Host"/>), which the start-up ties to its machine session. The command modules of
        /// the ND-100, the ND-500 and the S/370 find their machine the same way.
        /// </remarks>
        public ZXSpectrumCommandModule()
        {
            _session = null;
        }

        /// <summary>
        /// Saves the game as it stands now to a file.
        /// </summary>
        /// <param name="file">
        /// The file to make; its ending picks the kind.
        /// </param>
        /// <param name="ctx">
        /// Where the answer goes.
        /// </param>
        [Command(
            "zxspectrum.save",
            Description = "Save the game as it stands now: zxspectrum.save mygame.szx. The ending picks the kind: .szx, .z80 or .sna. A name without a folder goes to the machine's Programs folder. A file that is there already is not written over.",
            RequiresMachineThread = true)]
        public void Save(
            [Arg(Name = "file", Description = "File to make, ending in .szx, .z80 or .sna.", Required = true)] string file,
            ICommandContext ctx)
        {
            ZXSpectrumMachine? machine = Machine(ctx);
            if (machine == null) return;
            if (machine.SaveSnapshotFile(file, out string saved, out string problem))
            {
                ctx.Output.WriteLine("zxspectrum: saved to " + saved);
            }
            else
            {
                ctx.Output.WriteError("zxspectrum: not saved. " + problem);
            }
        }

        /// <summary>
        /// Works the tape deck: play, stop, rewind, or say how it stands.
        /// </summary>
        /// <param name="action">
        /// play, stop, rewind or status.
        /// </param>
        /// <param name="ctx">
        /// Where the answer goes.
        /// </param>
        [Command(
            "zxspectrum.tape",
            Description = "Tape deck: zxspectrum.tape play | stop | rewind | status. play starts the tape where it stands (use it when a game with several parts has stopped the tape); rewind goes to the start and plays; status (or nothing) says how the deck stands and where SAVE has written.",
            RequiresMachineThread = true)]
        public void Tape(
            [Arg(Name = "action", Description = "play, stop, rewind or status (default).")] string? action,
            ICommandContext ctx)
        {
            ZXSpectrumMachine? machine = Machine(ctx);
            if (machine == null) return;

            string what = string.IsNullOrWhiteSpace(action) ? "status" : action.Trim().ToLowerInvariant();
            if (what != "status" && !machine.HasTape)
            {
                ctx.Output.WriteError("zxspectrum: there is no tape in the deck. Open a .tap, .tzx, .pzx or .csw file first.");
                return;
            }

            switch (what)
            {
                case "play":
                    machine.PlayTape();
                    break;
                case "stop":
                    machine.StopTape();
                    break;
                case "rewind":
                    machine.RewindTape();
                    break;
                case "status":
                    break;
                default:
                    ctx.Output.WriteError("zxspectrum: '" + action + "' is not known. Use play, stop, rewind or status.");
                    return;
            }
            ctx.Output.WriteLine(Status(machine));
        }

        private static string Status(ZXSpectrumMachine machine)
        {
            string saved = machine.SavedTapeFile == null ? string.Empty : " SAVE has written to " + machine.SavedTapeFile + ".";
            if (!machine.HasTape) return "zxspectrum: no tape in the deck." + saved;

            TapeDeck deck = machine.TapeDeck;
            string name = machine.TapeName.Length == 0 ? "tape" : machine.TapeName;
            string state;
            switch (deck.StopCause)
            {
                case TapeStopCause.Playing:
                    state = deck.IsWaitingForStream ? "waiting for more of the tape to be sent" : "playing";
                    break;
                case TapeStopCause.EndOfTape:
                    state = "at its end (rewind to load again)";
                    break;
                case TapeStopCause.StopBlock:
                    state = "stopped by the tape itself (play goes on with the next part)";
                    break;
                default:
                    state = "stopped";
                    break;
            }
            return "zxspectrum: " + name + ", block " + Math.Min(deck.Position + 1, deck.BlockCount).ToString(CultureInfo.InvariantCulture) + " of "
                + deck.BlockCount.ToString(CultureInfo.InvariantCulture) + ", " + state + "." + saved;
        }

        private ZXSpectrumMachine? Machine(ICommandContext ctx)
        {
            // With a session the machine is the session's; without one (made by the scan of the start-up) it is the
            // host of the context, which is the running machine of the same session. Before, the second case gave
            // no machine at all, and both commands answered that no ZX Spectrum runs in the real programs.
            object? running = _session != null ? _session.Current : ctx.Host;
            ZXSpectrumMachine? machine = running as ZXSpectrumMachine;
            if (machine == null) ctx.Output.WriteError("zxspectrum: no ZX Spectrum is running.");
            return machine;
        }
    }
}
