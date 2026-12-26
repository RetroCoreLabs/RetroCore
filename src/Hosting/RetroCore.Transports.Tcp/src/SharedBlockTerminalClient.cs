//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the shared serial server.
#if !BROWSER
using System;
using System.Collections.Generic;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp
{
    /// <summary>Raised once when a 3270 client of the shared server has ended, so its server forgets it.</summary>
    /// <param name="client">The client that ended.</param>
    internal delegate void SharedBlockTerminalClientEnded(SharedBlockTerminalClient client);

    /// <summary>
    /// One 3270 client of the shared serial server's telnet side: picks the display station it
    /// goes to, then passes every byte it sends to that station's session until it leaves.
    /// </summary>
    /// <remarks>
    /// <para>Which station (serial-port-shared-server-design.md, "3270 terminals"):</para>
    /// <list type="number">
    ///   <item><description><c>@ADDRESS</c> after the terminal type (<c>IBM-3278-2@0C0</c>): that
    ///     station, if it is free and of the client's model; otherwise refused with the reason.</description></item>
    ///   <item><description><c>@GROUP</c> (a selector that is no station's address): the first free
    ///     station of that group and the client's model.</description></item>
    ///   <item><description>no selector: the first free station of the client's model that is in no
    ///     group (or in any group, with <see cref="SharedSerialServerOptions.Grouped3270ToAnyClient"/>);
    ///     none at all with <see cref="SharedServer3270Assign.NamedOnly"/>.</description></item>
    /// </list>
    /// <para>"Of the client's model": the display station's TN3270 negotiation takes only a client
    /// naming the station's own model, so a model-4 client is never given a model-2 station.</para>
    /// <para>When none fits, the client is shown a message on its own screen by any 3270 endpoint's
    /// protocol code and disconnected; with no 3270 endpoint at all there is no protocol code to say
    /// it with, and the connection is just closed.</para>
    /// <para>Printers (2026-12-02): a client sending <c>IBM-3287-1</c> (RFC 2355 section 7.1) is
    /// routed the same way, but only to endpoints of kind <c>3287</c> (model 1), and a display client
    /// only to endpoints of kind <c>3270</c>. A printer client has no screen, so when none fits its
    /// connection is closed without a message; the reason goes nowhere but the log of the server
    /// side.</para>
    /// <para>Runs on its own thread. The station's session runs the TN3270 protocol; this class
    /// only reads the socket and never interprets what it reads.</para>
    /// </remarks>
    internal sealed class SharedBlockTerminalClient : IBlockTerminalClient
    {
        private readonly IBlockTerminalRegistry? _registry;
        private readonly SharedSerialServerOptions _options;
        private readonly TelnetClientLink _link;
        private readonly string _terminalType;
        private readonly byte[] _sent;
        private readonly byte[] _received;
        private readonly SharedBlockTerminalClientEnded _ended;
        private int _endedOnce;
        private readonly string _serverEndPoint;
        private readonly string _clientEndPoint;

        /// <summary>Makes the client.</summary>
        /// <param name="registry">The machine's block terminals, or null when it has none.</param>
        /// <param name="options">The server's settings.</param>
        /// <param name="link">The client's raw connection (telnet commands NOT taken out: the station's protocol reads them).</param>
        /// <param name="terminalType">The terminal type the client sent.</param>
        /// <param name="sent">What the server sent while asking for the terminal type.</param>
        /// <param name="received">Every byte the client sent so far.</param>
        /// <param name="ended">Called once when the client has ended.</param>
        /// <param name="serverEndPoint">This computer's address and port the client connected to, or empty.</param>
        /// <param name="clientEndPoint">The client's address and port, or empty.</param>
        internal SharedBlockTerminalClient(IBlockTerminalRegistry? registry, SharedSerialServerOptions options, TelnetClientLink link,
            string terminalType, byte[] sent, byte[] received, SharedBlockTerminalClientEnded ended,
            string serverEndPoint = "", string clientEndPoint = "")
        {
            _serverEndPoint = serverEndPoint;
            _clientEndPoint = clientEndPoint;
            _registry = registry;
            _options = options;
            _link = link;
            _terminalType = terminalType;
            _sent = sent;
            _received = received;
            _ended = ended;
        }

        /// <inheritdoc />
        public string Holder => _link.Holder;

        /// <inheritdoc />
        public string ServerEndPoint => _serverEndPoint;

        /// <inheritdoc />
        public string ClientEndPoint => _clientEndPoint;

        /// <summary>Gets the station the client is on, or null (still choosing, refused, or gone).</summary>
        internal IBlockTerminalEndpoint? Station { get; private set; }

        /// <inheritdoc />
        public void Write(ReadOnlySpan<byte> bytes) => _link.Write(bytes);

        /// <inheritdoc />
        public void Close() => _link.Close();

        /// <summary>The client's thread: pick a station (or refuse), then pass bytes until the client goes.</summary>
        internal void Run()
        {
            IBlockTerminalSession? session = null;
            try
            {
                session = Choose();
                if (session == null) return;   // closed without a screen to say why on

                // The bytes already read were given to the session in the request; from here on
                // everything the client sends goes to it as it arrives.
                byte[] buffer = new byte[4096];
                while (true)
                {
                    int n = _link.Read(buffer);
                    if (n < 0) break;
                    if (n > 0) session.Feed(new ReadOnlySpan<byte>(buffer, 0, n));
                }
            }
            finally
            {
                session?.ClientGone();
                Station = null;
                _link.Close();
                if (Interlocked.Exchange(ref _endedOnce, 1) == 0) _ended(this);
            }
        }

        // Picks the station and returns its session, or a message session when none fits, or null
        // when not even a message can be shown.
        private IBlockTerminalSession? Choose()
        {
            IReadOnlyList<IBlockTerminalEndpoint> all = _registry != null ? _registry.BlockTerminals : Array.Empty<IBlockTerminalEndpoint>();
            Tn3270TerminalType type = Tn3270TerminalType.Parse(_terminalType, _options.Default3270Model);
            BlockTerminalRequest request = new BlockTerminalRequest(_terminalType, type.BaseType, type.Model, type.Extended, type.Selector, _sent, _received);

            string kind = type.Kind;
            string noun = kind == Tn3270TerminalType.KindPrinter ? "Printer" : "Display station";
            IBlockTerminalEndpoint? speaker = FirstOfKind(all, kind);
            if (!type.Valid) return Refuse(speaker, request, "Terminal type " + _terminalType + ": " + type.Problem);
            if (type.Extended && !_options.Accept3270Extended)
            {
                return Refuse(speaker, request, "Terminal type " + _terminalType + ": types ending in -E are switched off on this server (console.mux.3270.extended).");
            }

            // @ADDRESS: exactly that station.
            if (type.Selector.Length > 0)
            {
                IBlockTerminalEndpoint? named = FindByAddress(all, type.Selector);
                if (named != null)
                {
                    if (!string.Equals(named.Kind, kind, StringComparison.OrdinalIgnoreCase))
                    {
                        return Refuse(speaker, request, "Device " + named.Address + " is a " + named.Kind + "; your terminal type " + type.BaseType + " asks for a " + kind + ".");
                    }
                    if (named.Model != type.Model && !named.TakesAnyModel)
                    {
                        return Refuse(speaker, request, noun + " " + named.Address + " is a model " + named.Model + "; your terminal type asks for model " + type.Model + ".");
                    }
                    IBlockTerminalSession? s = Take(named, request);
                    if (s != null) return s;
                    return Refuse(speaker, request, noun + " " + named.Address + " is busy - " + (named.Holder ?? "in use") + ".");
                }
            }
            else if (_options.Assign3270 == SharedServer3270Assign.NamedOnly)
            {
                return Refuse(speaker, request, "This server gives display stations by name only. Add @ADDRESS or @GROUP to the terminal type, such as IBM-3278-2@0C0.");
            }

            // @GROUP, or no selector: the first free station that fits.
            bool anyInGroup = false;

            // A free station that was passed over only for its model: then "busy" would be untrue.
            int freeOtherModel = 0;
            for (int i = 0; i < all.Count; i++)
            {
                IBlockTerminalEndpoint e = all[i];
                if (!string.Equals(e.Kind, kind, StringComparison.OrdinalIgnoreCase)) continue;
                if (type.Selector.Length > 0)
                {
                    if (!string.Equals(e.Group, type.Selector, StringComparison.OrdinalIgnoreCase)) continue;
                    anyInGroup = true;
                }
                else if (e.Group.Length > 0 && !_options.Grouped3270ToAnyClient)
                {
                    continue;
                }
                if (e.IsBusy) continue;
                if (e.Model != type.Model && !e.TakesAnyModel)
                {
                    freeOtherModel = e.Model;
                    continue;
                }

                IBlockTerminalSession? s = Take(e, request);
                if (s != null) return s;   // else taken just now by another client: try the next
            }

            if (type.Selector.Length > 0 && !anyInGroup)
            {
                return Refuse(speaker, request, "'" + type.Selector + "' is no " + noun.ToLowerInvariant() + "'s address and no group's name on this machine.");
            }
            if (freeOtherModel != 0)
            {
                return Refuse(speaker, request, "No free " + noun.ToLowerInvariant() + " is a model " + type.Model
                    + "; a free one is a model " + freeOtherModel + ". Set your terminal to that model.");
            }

            return Refuse(speaker, request, _options.Busy3270Text);
        }

        private IBlockTerminalSession? Take(IBlockTerminalEndpoint endpoint, BlockTerminalRequest request)
        {
            IBlockTerminalSession? s = endpoint.TryConnect(request, this);
            if (s != null) Station = endpoint;
            return s;
        }

        // A message on the client's own screen, by any 3270 endpoint's protocol code; null when there is none.
        private IBlockTerminalSession? Refuse(IBlockTerminalEndpoint? speaker, BlockTerminalRequest request, string message)
        {
            // A type with no readable model cannot reach 3270 mode at all (the station's negotiation
            // takes only a model it can name), so there is no screen to show the message on. A
            // printer (model 1) has no screen either: its connection is just closed.
            if (speaker == null || request.Model < 2) return null;
            return speaker.ShowMessage(request, this, message);
        }

        // The first endpoint of a kind: its protocol code speaks the refusal message.
        private static IBlockTerminalEndpoint? FirstOfKind(IReadOnlyList<IBlockTerminalEndpoint> all, string kind)
        {
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Kind, kind, StringComparison.OrdinalIgnoreCase)) return all[i];
            }
            return null;
        }

        // A 3270-family endpoint (display or printer) by its device address.
        private static IBlockTerminalEndpoint? FindByAddress(IReadOnlyList<IBlockTerminalEndpoint> all, string address)
        {
            for (int i = 0; i < all.Count; i++)
            {
                if (IsBlockKind(all[i].Kind)
                    && string.Equals(all[i].Address, address, StringComparison.OrdinalIgnoreCase)) return all[i];
            }
            return null;
        }

        // True for the kinds this router hands clients to.
        private static bool IsBlockKind(string kind) =>
            string.Equals(kind, Tn3270TerminalType.KindDisplay, StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, Tn3270TerminalType.KindPrinter, StringComparison.OrdinalIgnoreCase);
    }
}
#endif
