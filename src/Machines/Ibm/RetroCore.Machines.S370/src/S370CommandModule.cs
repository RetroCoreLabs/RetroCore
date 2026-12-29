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
using RetroCore.Abstractions.Machines.OperatorPanel;

namespace RetroCore.Machines.S370
{
    /// <summary>One operator action of a command; returns the line to answer with.</summary>
    /// <returns>The answer.</returns>
    public delegate string S370OperatorAction();

    /// <summary>
    /// The operator keys of the System/360 and System/370 machines as host commands: load,
    /// start, store status, interrupt, restart and a console's REQUEST key.
    /// </summary>
    /// <remarks>
    /// Machine-scoped command module (the pattern of <c>Generic8080CommandModule</c>): both hosts
    /// find it in the machine's assembly when they start, and it is active only while an S/360 or
    /// S/370 machine is attached. Every key runs on the machine thread.
    /// </remarks>
    [CommandModule(
        Name = "s370",
        Category = CommandCategories.ThisMachine,
        Description = "IBM System/360 and System/370 operator keys (active only when such a machine is attached).",
        RequireContextType = typeof(S370MachineBase))]
    public sealed class S370CommandModule
    {
        /// <summary>The load key: initial program load from the device the ipl-device setting names.</summary>
        /// <param name="ctx">Context.</param>
        [Command("s370.load", Description = "Load key: reset, then initial program load from the device the ipl-device setting names. Then run the machine.", RequiresMachineThread = true)]
        public void Load(ICommandContext ctx)
        {
            PressPanelKey(ctx, "load", null);
        }

        /// <summary>The start key.</summary>
        /// <param name="ctx">Context.</param>
        [Command("s370.start", Description = "Start key: the CPU leaves the stopped state (no effect when it is not stopped).", RequiresMachineThread = true)]
        public void Start(ICommandContext ctx)
        {
            PressPanelKey(ctx, "start", null);
        }

        /// <summary>The store-status key.</summary>
        /// <param name="ctx">Context.</param>
        [Command("s370.store-status", Description = "Store-status key: the CPU's status goes to absolute 216-511; only while the CPU is stopped.", RequiresMachineThread = true)]
        public void StoreStatus(ICommandContext ctx)
        {
            PressPanelKey(ctx, "store-status", null);
        }

        /// <summary>The interrupt key.</summary>
        /// <param name="ctx">Context.</param>
        [Command("s370.interrupt", Description = "Interrupt key: an external interruption.", RequiresMachineThread = true)]
        public void Interrupt(ICommandContext ctx)
        {
            PressPanelKey(ctx, "interrupt", null);
        }

        /// <summary>The restart key.</summary>
        /// <param name="ctx">Context.</param>
        [Command("s370.restart", Description = "Restart key: a restart interruption (System/370 only).", RequiresMachineThread = true)]
        public void Restart(ICommandContext ctx)
        {
            PressPanelKey(ctx, "restart", null);
        }

        /// <summary>The REQUEST key of a console printer-keyboard.</summary>
        /// <param name="address">The console's device address, three hex digits.</param>
        /// <param name="ctx">Context.</param>
        [Command("s370.request", Description = "REQUEST key of the console printer-keyboard at an address (attention from that console).", RequiresMachineThread = true)]
        public void Request(
            [Arg(Name = "address", Description = "Device address of the console, three hex digits such as 009.", Required = true)] string address,
            ICommandContext ctx)
        {
            PressPanelKey(ctx, "request", address);
        }

        /// <summary>Mount a tape image on a 3420.</summary>
        /// <param name="address">The drive's device address.</param>
        /// <param name="file">The tape image.</param>
        /// <param name="access">rw or ro.</param>
        /// <param name="ctx">Context.</param>
        [Command("s370.tape-mount", Description = "Mount a tape image (AWS or HET) on the 3420 at an address: s370.tape-mount 480 work.aws [rw|ro]. ro = no write enable ring. A relative path is taken from the machine's media folder. The device list setting is not changed.", RequiresMachineThread = true)]
        public void TapeMount(
            [Arg(Name = "address", Description = "Device address of the tape unit, three hex digits such as 480.", Required = true)] string address,
            [Arg(Name = "file", Description = "Tape image file.", Required = true)] string file,
            [Arg(Name = "access", Description = "rw (default) or ro.")] string? access,
            ICommandContext ctx)
        {
            S370MachineBase? m = Machine(ctx);
            if (m == null || !TryAccess(access, ctx, out bool writable) || !TryAddress(address, ctx, out ushort a)) return;
            Act(ctx, () => { m.MountTape(a, file, writable); return "s370: tape " + file + " mounted on " + address + (writable ? " (rw)." : " (ro, file protected)."); });
        }

        /// <summary>Take the tape off a 3420.</summary>
        /// <param name="address">The drive's device address.</param>
        /// <param name="ctx">Context.</param>
        [Command("s370.tape-unmount", Description = "Take the tape off the 3420 at an address (the reel is removed; the unit becomes not ready): s370.tape-unmount 480.", RequiresMachineThread = true)]
        public void TapeUnmount(
            [Arg(Name = "address", Description = "Device address of the tape unit, three hex digits such as 480.", Required = true)] string address,
            ICommandContext ctx)
        {
            S370MachineBase? m = Machine(ctx);
            if (m == null || !TryAddress(address, ctx, out ushort a)) return;
            Act(ctx, () => { m.UnmountTape(a); return "s370: tape taken off " + address + "."; });
        }

        /// <summary>Mount a disk image on a disk drive.</summary>
        /// <param name="address">The drive's device address.</param>
        /// <param name="file">The CKD image.</param>
        /// <param name="access">rw or ro.</param>
        /// <param name="ctx">Context.</param>
        [Command("s370.disk-mount", Description = "Mount a CKD disk image on the disk drive at an address (its device type must match the drive): s370.disk-mount 190 work.3350 [rw|ro]. ro works on a 3330 or 3350 only. The device list setting is not changed.", RequiresMachineThread = true)]
        public void DiskMount(
            [Arg(Name = "address", Description = "Device address of the disk drive, three hex digits such as 190.", Required = true)] string address,
            [Arg(Name = "file", Description = "CKD image file.", Required = true)] string file,
            [Arg(Name = "access", Description = "rw (default) or ro.")] string? access,
            ICommandContext ctx)
        {
            S370MachineBase? m = Machine(ctx);
            if (m == null || !TryAccess(access, ctx, out bool writable) || !TryAddress(address, ctx, out ushort a)) return;
            Act(ctx, () => { m.MountDisk(a, file, writable); return "s370: volume " + file + " mounted on " + address + "."; });
        }

        /// <summary>Take the volume off a disk drive.</summary>
        /// <param name="address">The drive's device address.</param>
        /// <param name="ctx">Context.</param>
        [Command("s370.disk-unmount", Description = "Take the volume off the disk drive at an address (the drive becomes not ready): s370.disk-unmount 190.", RequiresMachineThread = true)]
        public void DiskUnmount(
            [Arg(Name = "address", Description = "Device address of the disk drive, three hex digits such as 190.", Required = true)] string address,
            ICommandContext ctx)
        {
            S370MachineBase? m = Machine(ctx);
            if (m == null || !TryAddress(address, ctx, out ushort a)) return;
            Act(ctx, () => { m.UnmountDisk(a); return "s370: volume taken off " + address + "."; });
        }

        /// <summary>Put a deck in a card reader's hopper.</summary>
        /// <param name="address">The reader's device address.</param>
        /// <param name="file">The deck file.</param>
        /// <param name="format">text or binary.</param>
        /// <param name="ctx">Context.</param>
        [Command("s370.deck", Description = "Put a deck file in the hopper of the card reader at an address, behind the cards already there: s370.deck 00C job.txt [text|binary]. text = one line per card, binary = 80-byte cards. Then press s370.button 00C eof and s370.button 00C ready.", RequiresMachineThread = true)]
        public void Deck(
            [Arg(Name = "address", Description = "Device address of the card reader, three hex digits such as 00C.", Required = true)] string address,
            [Arg(Name = "file", Description = "Deck file.", Required = true)] string file,
            [Arg(Name = "format", Description = "text (default) or binary.")] string? format,
            ICommandContext ctx)
        {
            S370MachineBase? m = Machine(ctx);
            if (m == null || !TryAddress(address, ctx, out ushort a)) return;
            string f = string.IsNullOrEmpty(format) ? "text" : format.Trim();
            bool binary = string.Equals(f, "binary", StringComparison.OrdinalIgnoreCase);
            if (!binary && !string.Equals(f, "text", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteError("s370: the format must be text or binary, not '" + f + "'.");
                return;
            }

            Act(ctx, () => "s370: " + m.LoadDeck(a, file, binary).ToString(CultureInfo.InvariantCulture) + " cards put in the hopper of " + address + ".");
        }

        /// <summary>List or press the keys on one device (card reader, card punch, printer, console).</summary>
        /// <param name="address">The device address.</param>
        /// <param name="key">The key's name, or empty to list the device's keys.</param>
        /// <param name="ctx">Context.</param>
        [Command("s370.button", Description = "Press a key on the device at an address: s370.button <address> <key>, such as s370.button 00C eof. Without a key: list that device's keys. A card reader has ready, not-ready and eof; a card punch and a 1403 or 3211 printer have ready and not-ready; a console has request, end, cancel, ready and not-ready (a 1052 no not-ready).", RequiresMachineThread = true)]
        public void Button(
            [Arg(Name = "address", Description = "Device address, three hex digits such as 00C.", Required = true)] string address,
            [Arg(Name = "key", Description = "The key: ready (start key), not-ready (stop key), eof (end-of-file key), request, end, cancel. Empty: list the keys.")] string? key,
            ICommandContext ctx)
        {
            S370MachineBase? m = Machine(ctx);
            if (m == null || !TryAddress(address, ctx, out ushort a)) return;
            IReadOnlyList<OperatorKey> keys;
            try
            {
                keys = m.DeviceKeys(a);
            }
            catch (ArgumentException ex)
            {
                ctx.Output.WriteError(ex.Message);
                return;
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                if (keys.Count == 0) ctx.Output.WriteLine("s370: the device at " + address + " has no keys.");
                for (int i = 0; i < keys.Count; i++) ctx.Output.WriteLine("  " + keys[i].Name + "  [" + keys[i].Label + "]  " + keys[i].Help);
                return;
            }

            for (int i = 0; i < keys.Count; i++)
            {
                if (string.Equals(keys[i].Name, key.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    OperatorKey k = keys[i];
                    Act(ctx, () => k.Press(null));
                    return;
                }
            }

            ctx.Output.WriteError("s370: the device at " + address + " has no key named '" + key.Trim() + "'. s370.button " + address + " lists its keys.");
        }

        /// <summary>Show the lights and state of a 3705 communications controller.</summary>
        /// <param name="address">The device address.</param>
        /// <param name="ctx">Context.</param>
        [Command("s370.3705-status", Description = "Lights and state of the 3705 communications controller at an address: s370.3705-status 660. Its keys: s370.button 660.", RequiresMachineThread = true)]
        public void Status3705(
            [Arg(Name = "address", Description = "Device address, three hex digits such as 660.", Required = true)] string address,
            ICommandContext ctx)
        {
            S370MachineBase? m = Machine(ctx);
            if (m == null || !TryAddress(address, ctx, out ushort a)) return;
            Act(ctx, () => m.Comm3705Status(a));
        }

        /// <summary>Show the communication lines of a 3705 communications controller.</summary>
        /// <param name="address">The device address.</param>
        /// <param name="ctx">Context.</param>
        [Command("s370.line-status", Description = "Communication lines of the 3705 or 2703 at an address: speed, far end, control fields, modem signals, TCP port; without lines the form of the 3705's line file: s370.line-status 660; for a 2703 give its first line's address: s370.line-status 020.", RequiresMachineThread = true)]
        public void LineStatus(
            [Arg(Name = "address", Description = "Device address, three hex digits such as 660.", Required = true)] string address,
            ICommandContext ctx)
        {
            S370MachineBase? m = Machine(ctx);
            if (m == null || !TryAddress(address, ctx, out ushort a)) return;
            Act(ctx, () => m.CommLineStatus(a));
        }

        /// <summary>
        /// Press one of the machine's operator panel keys (<see cref="S370MachineBase.OperatorPanel"/>) and
        /// write its answer: the <c>s370.*</c> key commands and the shared <c>panel.press</c> run the same keys.
        /// </summary>
        /// <param name="ctx">Context.</param>
        /// <param name="key">The key's panel name.</param>
        /// <param name="argument">The key's argument, or null.</param>
        private static void PressPanelKey(ICommandContext ctx, string key, string? argument)
        {
            S370MachineBase? m = Machine(ctx);
            if (m == null) return;
            OperatorKey? k = OperatorPanels.FindKey(m, key);
            if (k == null)
            {
                ctx.Output.WriteError("s370: the operator panel has no " + key + " key.");
                return;
            }

            Act(ctx, () => k.Press(argument));
        }

        /// <summary>Run one operator action and write its answer, or its plain-words error.</summary>
        /// <param name="ctx">Context.</param>
        /// <param name="action">The action; returns the answer line.</param>
        private static void Act(ICommandContext ctx, S370OperatorAction action)
        {
            try
            {
                ctx.Output.WriteLine(action());
            }
            catch (ArgumentException ex)
            {
                ctx.Output.WriteError(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                ctx.Output.WriteError(ex.Message);
            }
            catch (NotSupportedException ex)
            {
                ctx.Output.WriteError(ex.Message);
            }
            catch (System.IO.IOException ex)
            {
                ctx.Output.WriteError(ex.Message);
            }
            catch (System.IO.InvalidDataException ex)
            {
                ctx.Output.WriteError(ex.Message);
            }
        }

        /// <summary>Read a device address.</summary>
        /// <param name="text">Three hex digits.</param>
        /// <param name="ctx">Context, for the error.</param>
        /// <param name="address">The address.</param>
        /// <returns>True when valid.</returns>
        private static bool TryAddress(string text, ICommandContext ctx, out ushort address)
        {
            try
            {
                address = S370DeviceEntry.ParseAddress((text ?? string.Empty).Trim().ToUpperInvariant());
                return true;
            }
            catch (ArgumentException ex)
            {
                ctx.Output.WriteError(ex.Message);
                address = 0;
                return false;
            }
        }

        /// <summary>Read an access value: rw (the default) or ro.</summary>
        /// <param name="text">The value, or null.</param>
        /// <param name="ctx">Context, for the error.</param>
        /// <param name="writable">True for rw.</param>
        /// <returns>True when valid.</returns>
        private static bool TryAccess(string? text, ICommandContext ctx, out bool writable)
        {
            string a = string.IsNullOrEmpty(text) ? "rw" : text.Trim();
            writable = string.Equals(a, "rw", StringComparison.OrdinalIgnoreCase);
            if (writable || string.Equals(a, "ro", StringComparison.OrdinalIgnoreCase)) return true;
            ctx.Output.WriteError("s370: the access must be rw or ro, not '" + a + "'.");
            return false;
        }

        /// <summary>The attached machine, or null with an error written.</summary>
        /// <param name="ctx">Context.</param>
        /// <returns>The machine.</returns>
        private static S370MachineBase? Machine(ICommandContext ctx)
        {
            S370MachineBase? m = ctx.Host as S370MachineBase;
            if (m == null) ctx.Output.WriteError("No System/360 or System/370 machine is attached.");
            return m;
        }
    }
}
