//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Drop
{
    /// <summary>
    /// Executes a classified <see cref="DropAction"/> against the running machine.
    /// </summary>
    /// <remarks>
    /// All machine-mutating calls run inside <see cref="EmulationEngine.Invoke"/> so they are
    /// serialised with the CPU loop. Reading a text file happens first (plain I/O), then the keyboard
    /// enqueue runs under the lock. Loads are path-based, which works against any file system the host
    /// gives the machine — including the browser's in-memory MEMFS (a dropped file is written there first).
    /// </remarks>
    public static class DropRouter
    {
        /// <summary>Cap on a dropped text file pushed to the keyboard, so a huge file can't flood it.</summary>
        private const int MaxKeyboardTextChars = 64 * 1024;

        /// <summary>
        /// Applies a drop action and returns whether it succeeded plus a status message.
        /// </summary>
        /// <param name="action">The classified action.</param>
        /// <param name="machine">The running machine.</param>
        /// <param name="engine">The emulation engine (used to serialise mutations and reach the paste queue).</param>
        /// <returns>A tuple: <c>ok</c> is <c>true</c> when applied; <c>message</c> describes the outcome.</returns>
        public static (bool ok, string message) Apply(DropAction action, MachineBase machine, EmulationEngine engine)
        {
            switch (action.Kind)
            {
                case DropActionKind.Cartridge:
                    return ApplyCartridge(action, machine, engine);

                case DropActionKind.MountDisk:
                case DropActionKind.MountTape:
                case DropActionKind.MountHardDisk:
                    return ApplyMount(action, machine, engine);

                case DropActionKind.KeyboardText:
                    return ApplyKeyboardText(action, engine);

                case DropActionKind.Program:
                    return ApplyProgram(action, machine, engine);

                default:
                    return (false, action.Message);
            }
        }

        /// <summary>Inserts a dropped cartridge.</summary>
        private static (bool ok, string message) ApplyCartridge(DropAction action, MachineBase machine, EmulationEngine engine)
        {
            if (machine is not ICartridgeMachine cart)
            {
                return (false, "This machine has no cartridge slot.");
            }

            bool ok = false;
            engine.Invoke(() => ok = cart.InsertCartridgeFromFile(action.Path));
            return ok
                ? (true, action.Message)
                : (false, "Failed to insert cartridge " + System.IO.Path.GetFileName(action.Path) + ".");
        }

        /// <summary>Mounts a dropped image onto the resolved slot/unit.</summary>
        private static (bool ok, string message) ApplyMount(DropAction action, MachineBase machine, EmulationEngine engine)
        {
            if (machine is not IStorageMountable mountable)
            {
                return (false, "This machine has no storage slots.");
            }

            bool ok = false;
            engine.Invoke(() => ok = mountable.MountFile(action.SlotId, action.Unit, action.Path, false));
            if (ok)
            {
                return (true, action.Message);
            }
            // The machine's own reason when it gives one, the same text the Media tab and
            // retrocore-cli show (for example a CD's BIN file that needs its CUE sheet).
            string? problem = mountable.MediaProblem(action.SlotId, action.Unit, action.Path);
            return (false, problem ?? "Failed to mount " + System.IO.Path.GetFileName(action.Path) + ".");
        }

        /// <summary>Loads a dropped program image into the machine's memory and runs it.</summary>
        private static (bool ok, string message) ApplyProgram(DropAction action, MachineBase machine, EmulationEngine engine)
        {
            if (machine is not IProgramLoadable)
            {
                return (false, "This machine cannot load programs.");
            }

            bool ok = false;
            string problem = string.Empty;
            string note = string.Empty;
            engine.Invoke(() => ok = ProgramFileLoader.TryLoad(machine, action.Path, autoRun: true, out problem, out note));
            if (!ok)
            {
                // The machine's own reason when it gives one, the same sentence machine.load prints (a saved game of
                // the 128 dropped on a 48K). The file is named here, so the loader's lead that names it is left out.
                string reason = ProgramFileLoader.ReasonOf(action.Path, problem);
                string failed = "Failed to load " + System.IO.Path.GetFileName(action.Path) + ".";
                return (false, reason.Length > 0 ? failed + " " + reason : failed);
            }

            // What the machine says about the file it took goes into the status line with the warning sign, as the
            // window shows a machine's note about a disk.
            return (true, note.Length > 0 ? action.Message + "  \u26A0 " + note : action.Message);
        }

        /// <summary>Reads a dropped text file and pushes it into the keyboard queue.</summary>
        private static (bool ok, string message) ApplyKeyboardText(DropAction action, EmulationEngine engine)
        {
            string text;
            try
            {
                text = File.ReadAllText(action.Path);
            }
            catch (Exception ex)
            {
                return (false, "Could not read " + System.IO.Path.GetFileName(action.Path) + ": " + ex.Message);
            }

            if (text.Length > MaxKeyboardTextChars)
            {
                text = text.Substring(0, MaxKeyboardTextChars);
            }

            // The paste queue is drained on the CPU loop — enqueue under the engine lock.
            engine.Invoke(() => engine.PasteQueue.Enqueue(text));
            return (true, "Typing " + System.IO.Path.GetFileName(action.Path) + " (" + text.Length + " chars).");
        }
    }
}
