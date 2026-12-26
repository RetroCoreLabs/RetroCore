//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the shared serial server, which listens on raw TCP ports.
#if !BROWSER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// The settings of a machine's shared serial server (design
    /// <c>serial-port-shared-server-design.md</c>): who may connect, the key that brings the menu
    /// back, and the line shown at the top of the menu.
    /// </summary>
    /// <remarks>
    /// The host keeps one of these and gives it to each server it starts; the CLI command
    /// <c>console.mux</c> sets it, so every setting is a line of a machine's startup script.
    /// </remarks>
    public sealed class SharedSerialServerOptions
    {
        /// <summary>
        /// The default menu key: Ctrl+^ (byte 1Eh, "record separator").
        /// </summary>
        /// <remarks>
        /// Chosen because almost nothing a guest runs reads it: it is not a terminal control
        /// (Ctrl+C, Ctrl+S, Ctrl+Q, Ctrl+Z, Ctrl+\ all are), not an editor key in WordStar, emacs or
        /// the DOS editors, and telnet clients pass it on (unlike Ctrl+], which the telnet client
        /// itself takes). vi uses it to switch to the other file; pressing it twice sends one to
        /// the guest, so it is still there for vi. Followed by M it brings the menu back.
        /// </remarks>
        public const byte DefaultMenuKey = 0x1E;

        /// <summary>The second key of the menu sequence: after the menu key, M (either case) brings the menu back.</summary>
        public const byte MenuSecondKey = (byte)'m';

        /// <summary>The default top line of the menu.</summary>
        public const string DefaultBanner = "RetroCore shared serial ports";

        /// <summary>
        /// The default time, in milliseconds, the telnet side waits for a client to say what terminal
        /// it is before it shows the character-port menu. A chosen value, not from any standard: long
        /// enough for a TN3270 client on a slow link to answer, short enough that a raw TCP client
        /// that never answers sees the menu soon.
        /// </summary>
        public const int DefaultTerminalTypeWaitMilliseconds = 2000;

        /// <summary>The default display model for a 3270 terminal type that names none (<c>IBM-3278</c>): model 2 (24 x 80). A chosen value.</summary>
        public const int Default3270ModelValue = 2;

        /// <summary>The default text shown to a 3270 client when no display station is free for it.</summary>
        public const string DefaultBusy3270Text = "All 3270 display stations are busy. Try again later.";

        /// <summary>Script line name: 3270 mode of the telnet side (<c>auto</c>, <c>on</c>, <c>off</c>).</summary>
        public const string Line3270Mode = "console.mux.3270";

        /// <summary>Script line name: whether terminal types ending in <c>-E</c> are taken.</summary>
        public const string Line3270Extended = "console.mux.3270.extended";

        /// <summary>Script line name: milliseconds to wait for the client's terminal type.</summary>
        public const string Line3270Wait = "console.mux.3270.wait";

        /// <summary>Script line name: model for a 3270 terminal type that names none.</summary>
        public const string Line3270Model = "console.mux.3270.model";

        /// <summary>Script line name: how a 3270 client is given a display station (<c>first-free</c> or <c>named</c>).</summary>
        public const string Line3270Assign = "console.mux.3270.assign";

        /// <summary>Script line name: whether a client that names no group may be given a station in a group.</summary>
        public const string Line3270GroupedToAny = "console.mux.3270.grouped-to-any";

        /// <summary>Script line name: the text shown when no display station is free.</summary>
        public const string Line3270BusyText = "console.mux.3270.busy-text";

        /// <summary>The startup script command that says which network cards the server listens on.</summary>
        public const string LineListen = "console.mux.listen";

        /// <summary>The listen setting a new server starts with: every network card (Ronny, 2026-12-10).</summary>
        public const string DefaultListenAddress = "all";

        /// <summary>
        /// Gets or sets whether the telnet server takes connections only from this computer and
        /// the local network (private addresses). Default true: telnet has no login of its own and
        /// sends everything, the guest's own login included, as plain text, so it is not for the
        /// internet (Ronny, 2026-11-12).
        /// </summary>
        public bool LocalNetworkOnly { get; set; } = true;

        /// <summary>
        /// Gets or sets which network cards of this computer the telnet and SSH servers listen on:
        /// <c>all</c> (the default, every card), <c>local</c> (this computer only), a card's name
        /// as Windows shows it (its IPv4 addresses) or an IPv4 address; read by
        /// <see cref="RetroCore.Abstractions.Network.HostListenAddresses.TryResolve"/>.
        /// This picks where the server can be reached; <see cref="LocalNetworkOnly"/> still decides
        /// which telnet clients it takes. Added 2026-12-11 (Ronny's decision of 2026-12-10: own
        /// setting for the shared server, default all cards, a card by name means its IPv4 addresses).
        /// </summary>
        public string ListenAddress { get; set; } = DefaultListenAddress;

        /// <summary>Gets or sets the menu key, a control character (00h-1Fh). Default <see cref="DefaultMenuKey"/>.</summary>
        public byte MenuKey { get; set; } = DefaultMenuKey;

        /// <summary>Gets or sets the line shown at the top of the menu. Default <see cref="DefaultBanner"/>.</summary>
        public string Banner { get; set; } = DefaultBanner;

        /// <summary>
        /// Gets or sets the user name an SSH client must log in with. Empty (the default) means no
        /// login is set, and then the SSH server does not start: it never takes just any login.
        /// </summary>
        public string SshUser { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the password for <see cref="SshUser"/>. Empty means password login is off
        /// (a key file can still be used).
        /// </summary>
        /// <remarks>
        /// Kept as written, in the machine's startup script in the user's own settings folder, the
        /// same place the rest of the machine's settings are.
        /// </remarks>
        public string SshPassword { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the path of a key file in the OpenSSH <c>authorized_keys</c> form: one public
        /// key per line (<c>ecdsa-sha2-nistp256 AAAA... comment</c>). A client holding the private
        /// half of one of them logs in as <see cref="SshUser"/> without a password. Empty means key
        /// login is off.
        /// </summary>
        public string SshKeyFile { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the file the SSH server keeps its host key in. Made once, the first time the
        /// server starts, and used from then on, so clients see the same server every time. The host
        /// sets it to a file in the machine's own folder; empty means the host has not set it, and the
        /// SSH server does not start.
        /// </summary>
        public string SshHostKeyFile { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the 3270 mode of the telnet side (serial-port-shared-server-design.md,
        /// "3270 terminals"). <see cref="SharedServer3270Mode.Auto"/> (the default) turns it on when
        /// the machine offers at least one 3270 display station or 3287 printer, so a machine with 3270s needs no
        /// extra line; with it on, the server first asks each client for its terminal type.
        /// </summary>
        public SharedServer3270Mode Block3270Mode { get; set; } = SharedServer3270Mode.Auto;

        /// <summary>
        /// Gets or sets whether a terminal type ending in <c>-E</c> (<c>IBM-3278-2-E</c>, a terminal
        /// with extended attributes, RFC 1576 section 4) is taken. Default true: the display station
        /// takes those types today. TN3270E (RFC 2355) is a different thing: a telnet option the
        /// station's own session offers after the terminal type is read (RetroCore.Devices.S370.Display3270,
        /// Tn3270SessionOptions.OfferTn3270E), so this setting does not touch it.
        /// </summary>
        public bool Accept3270Extended { get; set; } = true;

        /// <summary>
        /// Gets or sets how long, in milliseconds, the telnet side waits for a client's terminal type
        /// when 3270 mode is on. Default <see cref="DefaultTerminalTypeWaitMilliseconds"/>.
        /// </summary>
        public int TerminalTypeWaitMilliseconds { get; set; } = DefaultTerminalTypeWaitMilliseconds;

        /// <summary>
        /// Gets or sets the model a 3270 terminal type with no model number (<c>IBM-3278</c>,
        /// <c>IBM-3279</c>) stands for, 2 to 5. Default <see cref="Default3270ModelValue"/>.
        /// </summary>
        public int Default3270Model { get; set; } = Default3270ModelValue;

        /// <summary>
        /// Gets or sets how a 3270 client that names no device address and no group is given a
        /// display station. Default <see cref="SharedServer3270Assign.FirstFree"/>.
        /// </summary>
        public SharedServer3270Assign Assign3270 { get; set; } = SharedServer3270Assign.FirstFree;

        /// <summary>
        /// Gets or sets whether a client that names no group may be given a display station that is
        /// in a group. Default false: a station given a group is kept for clients asking for it.
        /// </summary>
        public bool Grouped3270ToAnyClient { get; set; }

        /// <summary>Gets or sets the text shown to a 3270 client when no display station is free. Default <see cref="DefaultBusy3270Text"/>.</summary>
        public string Busy3270Text { get; set; } = DefaultBusy3270Text;

        /// <summary>
        /// Puts every setting back to its default. The host does this when a machine goes away, so
        /// the next machine does not run with the last one's login, key or host key file.
        /// </summary>
        public void ResetToDefaults()
        {
            LocalNetworkOnly = true;
            ListenAddress = DefaultListenAddress;
            MenuKey = DefaultMenuKey;
            Banner = DefaultBanner;
            SshUser = string.Empty;
            SshPassword = string.Empty;
            SshKeyFile = string.Empty;
            SshHostKeyFile = string.Empty;
            Block3270Mode = SharedServer3270Mode.Auto;
            Accept3270Extended = true;
            TerminalTypeWaitMilliseconds = DefaultTerminalTypeWaitMilliseconds;
            Default3270Model = Default3270ModelValue;
            Assign3270 = SharedServer3270Assign.FirstFree;
            Grouped3270ToAnyClient = false;
            Busy3270Text = DefaultBusy3270Text;
        }

        /// <summary>
        /// Says what is missing before an SSH server can start with these settings.
        /// </summary>
        /// <returns>Null when a user name and a password or key file are set; otherwise what is missing, in plain words.</returns>
        public string? SshLoginProblem()
        {
            if (string.IsNullOrWhiteSpace(SshUser))
            {
                return "No SSH login is set. Set a user name (console.mux.ssh.user) and a password (console.mux.ssh.password) or a key file (console.mux.ssh.keys) first.";
            }
            if (string.IsNullOrEmpty(SshPassword) && string.IsNullOrWhiteSpace(SshKeyFile))
            {
                return "The SSH user has no password and no key file. Set console.mux.ssh.password or console.mux.ssh.keys first.";
            }
            if (string.IsNullOrWhiteSpace(SshHostKeyFile))
            {
                return "No file is set for the SSH host key.";
            }
            return null;
        }

        /// <summary>
        /// Applies one 3270 setting line of the machine's startup script, such as
        /// <c>console.mux.3270 off</c> or <c>console.mux.3270.assign named</c>. A host routes every
        /// line whose name starts with <see cref="Line3270Mode"/> here, so the rules live once.
        /// </summary>
        /// <param name="name">The line's command name, such as <c>console.mux.3270.wait</c>.</param>
        /// <param name="value">Everything after the name, trimmed.</param>
        /// <param name="error">Why the line was refused, in plain words, when it was.</param>
        /// <returns>True when the line was one of the 3270 settings and was applied.</returns>
        public bool TryApply3270Setting(string? name, string? value, out string? error)
        {
            error = null;
            string n = (name ?? string.Empty).Trim();
            string v = (value ?? string.Empty).Trim();
            if (string.Equals(n, Line3270Mode, StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase)) Block3270Mode = SharedServer3270Mode.Auto;
                else if (string.Equals(v, "on", StringComparison.OrdinalIgnoreCase)) Block3270Mode = SharedServer3270Mode.On;
                else if (string.Equals(v, "off", StringComparison.OrdinalIgnoreCase)) Block3270Mode = SharedServer3270Mode.Off;
                else { error = Line3270Mode + " takes auto, on or off, not '" + v + "'."; return false; }
                return true;
            }
            if (string.Equals(n, Line3270Extended, StringComparison.OrdinalIgnoreCase))
            {
                if (!TryOnOff(v, out bool on)) { error = Line3270Extended + " takes on or off, not '" + v + "'."; return false; }
                Accept3270Extended = on;
                return true;
            }
            if (string.Equals(n, Line3270Wait, StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int ms) || ms < 100 || ms > 30000)
                {
                    error = Line3270Wait + " takes milliseconds from 100 to 30000, not '" + v + "'.";
                    return false;
                }
                TerminalTypeWaitMilliseconds = ms;
                return true;
            }
            if (string.Equals(n, Line3270Model, StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int model) || model < 2 || model > 5)
                {
                    error = Line3270Model + " takes a 3278 model from 2 to 5, not '" + v + "'.";
                    return false;
                }
                Default3270Model = model;
                return true;
            }
            if (string.Equals(n, Line3270Assign, StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(v, "first-free", StringComparison.OrdinalIgnoreCase)) Assign3270 = SharedServer3270Assign.FirstFree;
                else if (string.Equals(v, "named", StringComparison.OrdinalIgnoreCase)) Assign3270 = SharedServer3270Assign.NamedOnly;
                else { error = Line3270Assign + " takes first-free or named, not '" + v + "'."; return false; }
                return true;
            }
            if (string.Equals(n, Line3270GroupedToAny, StringComparison.OrdinalIgnoreCase))
            {
                if (!TryOnOff(v, out bool on)) { error = Line3270GroupedToAny + " takes on or off, not '" + v + "'."; return false; }
                Grouped3270ToAnyClient = on;
                return true;
            }
            if (string.Equals(n, Line3270BusyText, StringComparison.OrdinalIgnoreCase))
            {
                if (v.Length == 0 || v.Length > 1900)
                {
                    error = Line3270BusyText + " takes a text of 1 to 1900 characters (one model 2 screen holds 1920).";
                    return false;
                }
                Busy3270Text = v;
                return true;
            }
            return false;
        }

        /// <summary>
        /// The 3270 setting lines that differ from their defaults, in the form
        /// <see cref="TryApply3270Setting"/> reads, for a host that writes the running settings back
        /// into the startup script. Defaults are left out so a script stays short.
        /// </summary>
        /// <returns>The lines, possibly none.</returns>
        public List<string> Setting3270Lines()
        {
            List<string> lines = new List<string>();
            if (Block3270Mode != SharedServer3270Mode.Auto) lines.Add(Line3270Mode + " " + (Block3270Mode == SharedServer3270Mode.On ? "on" : "off"));
            if (!Accept3270Extended) lines.Add(Line3270Extended + " off");
            if (TerminalTypeWaitMilliseconds != DefaultTerminalTypeWaitMilliseconds) lines.Add(Line3270Wait + " " + TerminalTypeWaitMilliseconds.ToString(CultureInfo.InvariantCulture));
            if (Default3270Model != Default3270ModelValue) lines.Add(Line3270Model + " " + Default3270Model.ToString(CultureInfo.InvariantCulture));
            if (Assign3270 != SharedServer3270Assign.FirstFree) lines.Add(Line3270Assign + " named");
            if (Grouped3270ToAnyClient) lines.Add(Line3270GroupedToAny + " on");
            if (!string.Equals(Busy3270Text, DefaultBusy3270Text, StringComparison.Ordinal)) lines.Add(Line3270BusyText + " " + Busy3270Text);
            return lines;
        }

        /// <summary>
        /// The help line of each 3270 setting, as <c>name</c> and <c>help text</c> pairs in the order
        /// a help listing shows them. A host's help for <c>console.mux.3270...</c> prints these.
        /// </summary>
        /// <returns>Pairs of line name and help text.</returns>
        public static KeyValuePair<string, string>[] Help3270()
        {
            return new[]
            {
                new KeyValuePair<string, string>(Line3270Mode,
                    "auto|on|off - 3270 terminals on the shared telnet port. auto (default): on when the machine has a shared 3270 display station or 3287 printer. With it on, each telnet client is first asked for its terminal type: a TN3270 client (IBM-3278-n, IBM-3279-n) gets a display station, a TN3270 printer client (IBM-3287-1) a 3287 printer, any other client the serial port menu."),
                new KeyValuePair<string, string>(Line3270Extended,
                    "on|off - take terminal types ending in -E (extended attributes). Default on. TN3270E (RFC 2355) is not this setting; the station offers it itself."),
                new KeyValuePair<string, string>(Line3270Wait,
                    "<ms> - how long to wait for a client's terminal type before showing the serial port menu, 100-30000. Default 2000 (a chosen value)."),
                new KeyValuePair<string, string>(Line3270Model,
                    "<2-5> - the model a terminal type without a model number (IBM-3278) stands for. Default 2 (a chosen value)."),
                new KeyValuePair<string, string>(Line3270Assign,
                    "first-free|named - first-free (default): a client naming no station gets the first free one of its model; named: a client must add @ADDRESS or @GROUP to its terminal type (IBM-3278-2@0C0)."),
                new KeyValuePair<string, string>(Line3270GroupedToAny,
                    "on|off - may a client naming no group get a station that is in a group. Default off."),
                new KeyValuePair<string, string>(Line3270BusyText,
                    "<text> - shown on a 3270 client's screen when no display station is free. Default \"" + DefaultBusy3270Text + "\""),
            };
        }

        /// <summary>
        /// Reads a menu key written as <c>ctrl-X</c>, X being one of <c>@ A-Z [ \ ^ _</c>.
        /// </summary>
        /// <param name="text">The key as written, such as <c>ctrl-^</c> or <c>ctrl-b</c>.</param>
        /// <param name="key">The control character, when it reads.</param>
        /// <param name="error">Why it does not read, when it does not.</param>
        /// <returns>True when the text names a key that can be the menu key.</returns>
        /// <remarks>
        /// Refused: Ctrl+] (telnet clients keep it for their own menu, so it never arrives),
        /// Ctrl+M and Ctrl+J (they are Enter), Ctrl+H (backspace) and Ctrl+I (tab).
        /// </remarks>
        public static bool TryParseMenuKey(string? text, out byte key, out string? error)
        {
            key = 0;
            error = null;
            string value = (text ?? string.Empty).Trim();
            if (value.Length != 6 || !value.StartsWith("ctrl-", StringComparison.OrdinalIgnoreCase))
            {
                error = "'" + text + "' is not a menu key. Write ctrl- and one character, such as ctrl-^ or ctrl-b.";
                return false;
            }
            char c = char.ToUpperInvariant(value[5]);
            if (c < '@' || c > '_')
            {
                error = "'" + text + "': the character after ctrl- must be one of @ A-Z [ \\ ] ^ _.";
                return false;
            }
            byte b = (byte)(c - '@');
            if (b == 0x1D)
            {
                error = "ctrl-] cannot be the menu key: telnet clients keep it for their own menu, so it never reaches the server.";
                return false;
            }
            if (b == 0x0D || b == 0x0A || b == 0x08 || b == 0x09)
            {
                error = "'" + text + "' cannot be the menu key: it is Enter, backspace or tab, which every guest needs.";
                return false;
            }
            key = b;
            return true;
        }

        /// <summary>Writes a menu key the way <see cref="TryParseMenuKey"/> reads it.</summary>
        /// <param name="key">The control character.</param>
        /// <returns>The key as <c>ctrl-X</c>.</returns>
        public static string MenuKeyText(byte key)
        {
            return "ctrl-" + (char)('@' + (key & 0x1F));
        }

        /// <summary>
        /// True when an address is this computer or on a local network: loopback, the private IPv4
        /// ranges (10/8, 172.16/12, 192.168/16), IPv4 link-local (169.254/16), IPv6 link-local
        /// (fe80::/10) and IPv6 unique local (fc00::/7).
        /// </summary>
        /// <param name="address">The client's address.</param>
        /// <returns>True when the address is local.</returns>
        public static bool IsLocalNetwork(IPAddress address)
        {
            if (address == null) return false;
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            if (IPAddress.IsLoopback(address)) return true;
            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                byte[] b = address.GetAddressBytes();
                return b[0] == 10
                    || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                    || (b[0] == 192 && b[1] == 168)
                    || (b[0] == 169 && b[1] == 254);
            }
            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                byte[] b = address.GetAddressBytes();
                return address.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC;
            }
            return false;
        }

        // on/off as a script line writes it.
        private static bool TryOnOff(string text, out bool on)
        {
            on = string.Equals(text, "on", StringComparison.OrdinalIgnoreCase);
            return on || string.Equals(text, "off", StringComparison.OrdinalIgnoreCase);
        }
    }
}
#endif
