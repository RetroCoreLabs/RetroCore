//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the shared serial server.
#if !BROWSER
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp
{
    /// <summary>What a line typed at the shared server's menu asks for.</summary>
    public enum SharedPortChoice
    {
        /// <summary>A free port: the one at the index given.</summary>
        Port = 0,

        /// <summary>A port that is in use: refused, the menu is shown again.</summary>
        Busy = 1,

        /// <summary>Not a number on the list, not Enter and not Q.</summary>
        Invalid = 2,

        /// <summary>Q: leave the server.</summary>
        Quit = 3,
    }

    /// <summary>
    /// The menu of the machine's shared serial server, the same for telnet and SSH: the list of
    /// the machine's shared ports with free or busy, and what a typed line picks.
    /// </summary>
    /// <remarks>
    /// <para>Only ports set to <c>shared</c> are listed (<see cref="ICharacterDeviceRegistry.IsShared"/>).
    /// A port is busy when a client of the server holds it (<see cref="SharedPortTable"/>, which
    /// also says who) or when anything else is attached to it on this computer
    /// (<see cref="ICharacterDeviceRegistry.IsBusy"/>).</para>
    /// <para>Enter takes the first free port; a number takes that port; a busy port is refused
    /// with a line saying so (Ronny, 2026-11-12).</para>
    /// </remarks>
    public static class SharedPortMenu
    {
        /// <summary>The machine's shared ports in the machine's order, each with whether it is free and who holds it.</summary>
        /// <param name="registry">The machine's character devices.</param>
        /// <param name="table">The ports the server's clients hold.</param>
        /// <returns>The list; empty when the machine shares no port.</returns>
        public static List<SharedPortEntry> List(ICharacterDeviceRegistry registry, SharedPortTable table)
        {
            List<SharedPortEntry> list = new List<SharedPortEntry>();
            IReadOnlyList<IMachineConsole> devices = registry.Devices;
            for (int i = 0; i < devices.Count; i++)
            {
                IMachineConsole device = devices[i];
                if (!registry.IsShared(device.Name)) continue;
                string? holder = table.HolderOf(device.Name);
                if (holder == null && registry.IsBusy(device.Name)) holder = "in use on this computer";
                list.Add(new SharedPortEntry(device, LabelOf(device), holder));
            }
            return list;
        }

        /// <summary>
        /// The name a person knows a port by: the name the guest uses (COM1), then in brackets the
        /// device name and where the port is (its card's slot) when the machine says
        /// (<see cref="IConsolePlace"/>); the device name alone when the machine gives no other.
        /// </summary>
        /// <param name="device">The port.</param>
        /// <returns>The label, such as <c>COM1 (tty0, ISA slot 2)</c>, <c>COM1 (tty0)</c> or <c>ttyb</c>.</returns>
        public static string LabelOf(IMachineConsole device)
        {
            string place = device is IConsolePlace placed ? placed.Place : string.Empty;
            if (device is IConsoleDisplayName named && !string.IsNullOrEmpty(named.DisplayName)
                && !string.Equals(named.DisplayName, device.Name, System.StringComparison.OrdinalIgnoreCase))
            {
                return named.DisplayName + " (" + device.Name + (string.IsNullOrEmpty(place) ? string.Empty : ", " + place) + ")";
            }
            return string.IsNullOrEmpty(place) ? device.Name : device.Name + " (" + place + ")";
        }

        /// <summary>Counts the free ports of a list.</summary>
        /// <param name="list">The list from <see cref="List"/>.</param>
        /// <returns>The number of free ports.</returns>
        public static int FreeCount(List<SharedPortEntry> list)
        {
            int free = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Free) free++;
            }
            return free;
        }

        /// <summary>The menu as text, lines ended by CR LF.</summary>
        /// <param name="list">The list from <see cref="List"/>, with at least one free port.</param>
        /// <param name="options">The server's settings (the top line, the menu key).</param>
        /// <returns>The menu and the prompt.</returns>
        public static string Render(List<SharedPortEntry> list, SharedSerialServerOptions options)
        {
            StringBuilder sb = new StringBuilder(256);
            sb.Append("\r\n").Append(options.Banner).Append("\r\n");
            for (int i = 0; i < list.Count; i++)
            {
                SharedPortEntry e = list[i];
                sb.Append(' ').Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(") ")
                  .Append(e.Label.PadRight(20)).Append(' ');
                sb.Append(e.Free ? "free" : "busy - " + e.Holder);
                sb.Append("\r\n");
            }
            sb.Append("Pick a port number, Enter for the first free port, Q to leave.\r\n");
            sb.Append("Once on a port, ").Append(KeyName(options.MenuKey)).Append(" then M brings this menu back.\r\n> ");
            return sb.ToString();
        }

        /// <summary>A control key as a person reads it: <c>Ctrl+^</c>.</summary>
        /// <param name="key">The control character.</param>
        /// <returns>The key's name.</returns>
        public static string KeyName(byte key)
        {
            return "Ctrl+" + (char)('@' + (key & 0x1F));
        }

        /// <summary>What a typed line picks.</summary>
        /// <param name="line">The line, without its Enter.</param>
        /// <param name="list">The list the client was shown.</param>
        /// <param name="index">The index in <paramref name="list"/> of the port picked (or refused as busy); -1 otherwise.</param>
        /// <returns>What the line asks for.</returns>
        public static SharedPortChoice Choose(string line, List<SharedPortEntry> list, out int index)
        {
            index = -1;
            string s = (line ?? string.Empty).Trim();
            if (s.Length == 0)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].Free)
                    {
                        index = i;
                        return SharedPortChoice.Port;
                    }
                }
                return SharedPortChoice.Invalid;
            }
            if (s.Length == 1 && (s[0] == 'q' || s[0] == 'Q')) return SharedPortChoice.Quit;
            if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1 || n > list.Count)
            {
                return SharedPortChoice.Invalid;
            }
            index = n - 1;
            return list[index].Free ? SharedPortChoice.Port : SharedPortChoice.Busy;
        }
    }

    /// <summary>One line of the shared server's port list.</summary>
    public sealed class SharedPortEntry
    {
        /// <summary>Makes a line.</summary>
        /// <param name="device">The port.</param>
        /// <param name="label">The name shown.</param>
        /// <param name="holder">Who holds it, or null when it is free.</param>
        public SharedPortEntry(IMachineConsole device, string label, string? holder)
        {
            Device = device;
            Label = label;
            Holder = holder;
        }

        /// <summary>Gets the port.</summary>
        public IMachineConsole Device { get; }

        /// <summary>Gets the name shown, such as <c>COM1 (tty0)</c>.</summary>
        public string Label { get; }

        /// <summary>Gets who holds the port (<c>telnet from 192.168.1.20</c>), or null when it is free.</summary>
        public string? Holder { get; }

        /// <summary>Gets whether the port is free.</summary>
        public bool Free => Holder == null;
    }
}
#endif
