//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the shared serial server; excluded from the net10.0-browser build.
#if !BROWSER
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp
{
    /// <summary>Raised once when a shared-server client has ended, so its server forgets it.</summary>
    /// <param name="client">The client that ended.</param>
    internal delegate void SharedPortClientEnded(SharedPortClient client);

    /// <summary>
    /// One client of the shared serial server, telnet or SSH: the menu, then a port, then the
    /// menu again or the end.
    /// </summary>
    /// <remarks>
    /// <para>Runs on its own thread (<see cref="Run"/>). The port is attached and detached on the
    /// machine thread (<see cref="ICharacterDeviceRegistry.PostAttach"/>), so the machine never sees
    /// this thread; typed bytes go through the port's own thread-safe input queue
    /// (<see cref="IMachineConsole.TryWriteByte"/>), as for every other transport.</para>
    /// <para>Up to 2026-11-18 this was the telnet server's own nested class, and the SSH server had
    /// a second menu of its own that listed every free device, shared or not. Both now run this.</para>
    /// </remarks>
    internal sealed class SharedPortClient
    {
        private readonly ICharacterDeviceRegistry _registry;
        private readonly SharedPortTable _table;
        private readonly SharedSerialServerOptions _options;
        private readonly SharedClientLink _link;
        private readonly string _spec;
        private readonly SharedPortClientEnded _ended;
        private readonly MenuKeyFilter _keys;

        private SharedPortBinding? _binding;
        private volatile bool _closed;
        private int _endedOnce;

        // The last byte the menu took was CR: a telnet client follows it with LF or NUL, which
        // belongs to that Enter and must not reach the guest or the next menu line.
        private bool _afterCr;

        /// <summary>Makes a client session.</summary>
        /// <param name="registry">The machine's character-device registry.</param>
        /// <param name="table">Who holds which shared port, shared by every server of the machine.</param>
        /// <param name="options">The server's settings (menu key, menu top line).</param>
        /// <param name="link">The client's connection.</param>
        /// <param name="spec">What the port's attach records as its connection, such as <c>shared-telnet:2300</c>.</param>
        /// <param name="ended">Called once when the client has ended.</param>
        internal SharedPortClient(ICharacterDeviceRegistry registry, SharedPortTable table, SharedSerialServerOptions options,
            SharedClientLink link, string spec, SharedPortClientEnded ended)
        {
            _registry = registry;
            _table = table;
            _options = options;
            _link = link;
            _spec = spec;
            _ended = ended;
            _keys = new MenuKeyFilter(options.MenuKey);
        }

        /// <summary>
        /// The client's thread: menu, port, menu again, until the client leaves.
        /// </summary>
        internal void Run()
        {
            while (!_closed)
            {
                List<SharedPortEntry> list = SharedPortMenu.List(_registry, _table);
                if (list.Count == 0)
                {
                    WriteLine("This machine shares no serial ports. Set a serial port to 'shared' in the machine's settings.");
                    break;
                }
                if (SharedPortMenu.FreeCount(list) == 0)
                {
                    WriteLine("All shared serial ports are busy. Try again later. Disconnecting.");
                    break;
                }
                WriteText(SharedPortMenu.Render(list, _options));

                string? line = ReadLine();
                if (line == null) break;   // the client left

                SharedPortChoice choice = SharedPortMenu.Choose(line, list, out int index);
                if (choice == SharedPortChoice.Quit) break;
                if (choice == SharedPortChoice.Invalid)
                {
                    WriteLine("'" + line.Trim() + "' is not on the list.");
                    continue;
                }
                SharedPortEntry entry = list[index];
                if (choice == SharedPortChoice.Busy)
                {
                    WriteLine(entry.Label + " is busy - " + entry.Holder + ". Pick a free port.");
                    continue;
                }
                if (!TakePort(entry))
                {
                    WriteLine(entry.Label + " was taken just now. Pick another port.");
                    continue;
                }

                WriteLine("Connected to " + entry.Label + ". " + SharedPortMenu.KeyName(_options.MenuKey) + " then M brings the menu back.");
                bool wantsMenu = RunOnPort(entry.Device);
                LeavePort();
                if (!wantsMenu) break;
                WriteLine(string.Empty);
                WriteLine("Left " + entry.Label + ".");
            }
            Close();
        }

        /// <summary>
        /// Leaves any port, frees it and ends the connection. Safe to call more than once, from the
        /// client's thread or the server's stop.
        /// </summary>
        internal void Close()
        {
            _closed = true;
            LeavePort();
            _link.Close();
            if (Interlocked.Exchange(ref _endedOnce, 1) == 0) _ended(this);
        }

        // Takes the port in the table and asks the machine thread to attach it.
        private bool TakePort(SharedPortEntry entry)
        {
            string name = entry.Device.Name;
            if (_registry.IsBusy(name)) return false;
            if (!_table.TryTake(name, _link.Holder)) return false;
            SharedPortBinding binding = new SharedPortBinding(_link, name);
            binding.OnClosed += OnTakenAway;
            _binding = binding;
            _keys.Reset();
            _registry.PostAttach(name, binding, _spec);
            return true;
        }

        // Leaves the port the client is on, if any: no more output, detach on the machine thread,
        // port free in the table.
        private void LeavePort()
        {
            SharedPortBinding? binding = Interlocked.Exchange(ref _binding, null);
            if (binding == null) return;
            binding.Leave();
            _registry.PostDetach(binding);
            _table.Free(binding.DeviceName);
        }

        // The machine side detached the port while the client was on it (console.detach, the
        // machine stopping): tell the client and disconnect.
        private void OnTakenAway(SharedPortBinding binding)
        {
            _table.Free(binding.DeviceName);
            Interlocked.CompareExchange(ref _binding, null, binding);
            WriteLine(string.Empty);
            WriteLine("The port was disconnected on the machine.");
            _closed = true;
            _link.Close();
        }

        // On the port: typed bytes to the port until the menu key sequence (true) or the client
        // is gone (false).
        private bool RunOnPort(IMachineConsole device)
        {
            byte[] buf = new byte[256];
            Span<byte> toGuest = stackalloc byte[2];
            while (!_closed)
            {
                int n = _link.Read(buf);
                if (n < 0) return false;
                for (int i = 0; i < n; i++)
                {
                    byte b = buf[i];
                    if (_afterCr)
                    {
                        _afterCr = false;
                        if (b == 0x0A || b == 0x00) continue;   // the rest of the menu's Enter
                    }
                    if (_keys.Feed(b, toGuest, out int count)) return true;
                    // The client is a terminal: on a 7-bit line (ConsoleLineFormat) each byte reaches the
                    // machine with the parity bit.
                    ConsoleLineFormat line = ConsoleLineFormats.Of(device);
                    for (int k = 0; k < count; k++) device.TryWriteByte(line.FromTerminal(toGuest[k]));
                }
            }
            return false;
        }

        // One menu line, echoed (telnet: the server said WILL ECHO; SSH: the client asked for a
        // terminal, which leaves echoing to the server); null when the client left. Reads one byte
        // at a time so nothing typed after Enter is taken from the port that follows.
        private string? ReadLine()
        {
            StringBuilder line = new StringBuilder(8);
            byte[] one = new byte[1];
            while (!_closed)
            {
                int n = _link.Read(one);
                if (n < 0) return null;
                if (n == 0) continue;   // only the carrier's own control bytes
                byte b = one[0];

                if (_afterCr)
                {
                    _afterCr = false;
                    if (b == 0x0A || b == 0x00) continue;
                }
                if (b == (byte)'\r' || b == (byte)'\n')
                {
                    _afterCr = b == (byte)'\r';
                    WriteText("\r\n");
                    return line.ToString();
                }
                if (b == 8 || b == 127)   // backspace / delete
                {
                    if (line.Length > 0)
                    {
                        line.Length -= 1;
                        WriteText("\b \b");
                    }
                    continue;
                }
                if (b >= 0x20 && b < 0x7F && line.Length < 16)
                {
                    line.Append((char)b);
                    _link.Write(one);
                }
            }
            return null;
        }

        private void WriteLine(string text)
        {
            WriteText(text + "\r\n");
        }

        private void WriteText(string text)
        {
            _link.Write(Encoding.ASCII.GetBytes(text));
        }
    }
}
#endif
