//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RetroCore.Buses.S370Channel;
using RetroCore.Devices.S370.CommLines;
using RetroCore.Devices.S370.Tcu2703;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The 2703 transmission control type of the device list (type <c>2703</c>): one line set,
    /// one subchannel per line at the entry's address and the ones after it (GA27-2703-2 page 13),
    /// each start-stop line with a terminal a person reaches over telnet, each binary synchronous
    /// line with a TCP line end another program connects to.
    /// </summary>
    /// <remarks>
    /// Entry text <c>2703:ADDRESS[:KIND[:LINES[:PORT[:LISTEN[:SPEED[:LINE[:CONNECT]]]]]]]</c>: KIND is
    /// <c>tty</c> (Teletype Model 33 on TWX, Telegraph Terminal Control Type II, the default),
    /// <c>2741c</c> or <c>2741e</c> (IBM 2741 in correspondence or PTTC/EBCD code, IBM Terminal
    /// Control Type I with the 2741 Break feature), or <c>bsc</c> (binary synchronous, EBCDIC,
    /// GA27-2703-2 pages 47-64); LINES 1 to 8 (1 to 4 for bsc, default 8, 4 for bsc); PORT the
    /// telnet port of the first line - for bsc the TCP port of its line end (a
    /// <see cref="TcpLineStation"/>: the line's bits as records, the connection is the call) -,
    /// line n on PORT + n, or <c>-</c> for none (the default);
    /// LISTEN the address the ports listen on (default 127.0.0.1); SPEED in bits a second, such as
    /// 110 or 134.5, 0 for the kind's own (110 for tty, 134.5 for 2741, 2400 for bsc); LINE <c>switched</c>
    /// (dial-up: Enable waits for a caller, the default) or <c>leased</c>; CONNECT, for bsc,
    /// <c>listen</c> (the default) or <c>call</c>: each line end calls its far end at LISTEN (then a
    /// host name or address) and PORT (+ n), and calls again every second while it is not there - so
    /// two machines' bsc lines are linked, one listening and one calling.
    /// </remarks>
    public sealed class S370Tcu2703DeviceType : IS370DeviceType, IS370DeviceTypeValueCounts, IS370DeviceTypeAddressCount
    {
        /// <summary>Type name.</summary>
        public const string TypeName = "2703";

        /// <summary>The values a 2703 entry takes.</summary>
        public const string Declaration = "address:Device address of the first line (3 hex digits, such as 020):text"
            + ";kind:Terminals (tty for Teletype on TWX, 2741c or 2741e for IBM 2741 in correspondence or EBCD code, bsc for binary synchronous lines reached over TCP):text"
            + ";lines:Lines (one device address each):int:1:8"
            + ";port:Telnet port of the first line (for bsc the TCP port of its line end), the next lines on the ports after it (- for none):text"
            + ";listen:Address the telnet ports listen on:text"
            + ";speed:Line speed in bits a second (0 for the terminals' own - 110, 134.5, or 2400 for bsc):text"
            + ";line:Line (switched for dial-up, leased):text"
            + ";connect:For bsc, listen for the far end (listen) or call it at the listen address and port (call):text";

        /// <summary>Kind value: Teletype.</summary>
        public const string KindTty = "tty";

        /// <summary>Kind value: 2741, correspondence code.</summary>
        public const string Kind2741Correspondence = "2741c";

        /// <summary>Kind value: 2741, PTTC/EBCD code.</summary>
        public const string Kind2741Ebcd = "2741e";

        /// <summary>Kind value: binary synchronous.</summary>
        public const string KindBsc = "bsc";

        /// <summary>Connect value: the bsc line ends call their far ends.</summary>
        public const string ConnectCall = "call";

        /// <summary>Connect value: the bsc line ends listen (the default).</summary>
        public const string ConnectListen = "listen";

        /// <inheritdoc/>
        public string Name => TypeName;

        /// <inheritdoc/>
        public string Description => "IBM 2703 transmission control: one line set, start-stop terminals reached over telnet or binary synchronous lines over TCP";

        /// <inheritdoc/>
        public string ParameterDeclaration => Declaration;

        /// <inheritdoc/>
        public bool AcceptsValueCount(int count) => count >= 1 && count <= 8;

        /// <inheritdoc/>
        public int AddressCount(S370DeviceEntry entry) => TryGroup(entry, out Tcu2703Group? group, out _) ? group!.Lines : 1;

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error) => TryGroup(entry, out _, out error);

        /// <inheritdoc/>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            if (!TryGroup(entry, out Tcu2703Group? group, out string error)) throw new ArgumentException(error);
            bool call = Calls(entry);
            TelnetTerminalPort?[] ports = new TelnetTerminalPort?[group!.Lines];
            TcpLineStation?[] lineEnds = new TcpLineStation?[group.Lines];
            ILineStation?[] stations = new ILineStation?[group.Lines];
            if (group.FirstPort >= 0 && group.Kind == Tcu2703LineKind.BinarySynchronous)
            {
                // A binary synchronous line's far end is another program over TCP: the line's bits
                // both ways and request to send, the connection being the call (TcpLineStation).
                for (int i = 0; i < lineEnds.Length; i++)
                {
                    TcpLineStation lineEnd = new TcpLineStation(new CommLineSettings
                    {
                        Station = CommLineStationKind.Tcp,
                        ListenAddress = call ? new CommLineSettings().ListenAddress : group.ListenAddress,
                        Port = call || group.FirstPort == 0 ? 0 : group.FirstPort + i,
                        CallHost = call ? group.ListenAddress : null,
                        CallPort = call ? group.FirstPort + i : 0,
                        MilliBitsPerSecond = group.Speed,
                        Switched = group.Switched,
                    });
                    lineEnds[i] = lineEnd;
                    stations[i] = lineEnd;
                }
            }
            else if (group.FirstPort >= 0)
            {
                for (int i = 0; i < ports.Length; i++)
                {
                    TelnetTerminalPort port = new TelnetTerminalPort(group.ListenAddress, group.FirstPort == 0 ? 0 : group.FirstPort + i);
                    ports[i] = port;
                    IStartStopTerminal? terminal = group.Kind switch
                    {
                        Tcu2703LineKind.Teletype => new Teletype33Terminal(port),
                        Tcu2703LineKind.Ibm2741Correspondence => new Ibm2741Terminal(Ibm2741CodeKind.Correspondence, port),
                        Tcu2703LineKind.Ibm2741Ebcd => new Ibm2741Terminal(Ibm2741CodeKind.Ebcd, port),
                        _ => null,
                    };
                    if (terminal != null) stations[i] = new StartStopTerminalStation(terminal, port);
                }
            }

            Ibm2703 tcu = new Ibm2703(group, stations);
            IS370Device[] more = new IS370Device[group.Lines - 1];
            for (int i = 0; i < more.Length; i++) more[i] = tcu.Line(i + 1);
            return new S370InstalledDevice(entry, tcu.Line(0), null, tcu, new S370Tcu2703Service(tcu, ports, lineEnds, "2703 at " + entry.AddressText))
            {
                MoreDevices = more,
            };
        }

        /// <summary>Whether an entry's bsc line ends call their far ends.</summary>
        private static bool Calls(S370DeviceEntry entry) => string.Equals(entry.ValueOr(7, ConnectListen), ConnectCall, StringComparison.OrdinalIgnoreCase);

        /// <summary>Read an entry.</summary>
        private static bool TryGroup(S370DeviceEntry entry, out Tcu2703Group? group, out string error)
        {
            group = null;
            error = string.Empty;
            string kindText = entry.ValueOr(1, KindTty);
            Tcu2703LineKind kind;
            if (string.Equals(kindText, KindTty, StringComparison.OrdinalIgnoreCase)) kind = Tcu2703LineKind.Teletype;
            else if (string.Equals(kindText, Kind2741Correspondence, StringComparison.OrdinalIgnoreCase)) kind = Tcu2703LineKind.Ibm2741Correspondence;
            else if (string.Equals(kindText, Kind2741Ebcd, StringComparison.OrdinalIgnoreCase)) kind = Tcu2703LineKind.Ibm2741Ebcd;
            else if (string.Equals(kindText, KindBsc, StringComparison.OrdinalIgnoreCase)) kind = Tcu2703LineKind.BinarySynchronous;
            else
            {
                error = "the 2703 terminals must be tty, 2741c, 2741e or bsc, not '" + kindText + "'.";
                return false;
            }

            string linesText = entry.ValueOr(2, kind == Tcu2703LineKind.BinarySynchronous ? "4" : "8");
            if (!int.TryParse(linesText, NumberStyles.None, CultureInfo.InvariantCulture, out int lines))
            {
                error = "the 2703 line count must be a number, not '" + linesText + "'.";
                return false;
            }

            string portText = entry.ValueOr(3, "-");
            int port = -1;
            if (portText != "-" && !string.Equals(portText, "none", StringComparison.OrdinalIgnoreCase)
                && (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port > 65535))
            {
                error = "the 2703 telnet port must be 0 to 65535 or -, not '" + portText + "'.";
                return false;
            }

            string connectText = entry.ValueOr(7, ConnectListen);
            bool call = string.Equals(connectText, ConnectCall, StringComparison.OrdinalIgnoreCase);
            if (!call && !string.Equals(connectText, ConnectListen, StringComparison.OrdinalIgnoreCase))
            {
                error = "the 2703 connect value must be listen or call, not '" + connectText + "'.";
                return false;
            }

            if (call && (kind != Tcu2703LineKind.BinarySynchronous || port <= 0))
            {
                error = "the 2703 can call only for bsc lines, with the far end's port (not 0 or -).";
                return false;
            }

            // A line end that calls takes the far end's host there, a name or an address.
            string listen = entry.ValueOr(4, "127.0.0.1");
            if (!call && !IPAddress.TryParse(listen, out _))
            {
                error = "the 2703 listen address must be an IP address, not '" + listen + "'.";
                return false;
            }

            string speedText = entry.ValueOr(5, "0");
            if (!decimal.TryParse(speedText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal speed) || speed > 56_000 || speed * 1000 != decimal.Truncate(speed * 1000))
            {
                error = "the 2703 line speed must be 0 to 56000 bits a second with at most three decimals, not '" + speedText + "'.";
                return false;
            }

            string lineText = entry.ValueOr(6, "switched");
            bool switched = string.Equals(lineText, "switched", StringComparison.OrdinalIgnoreCase);
            if (!switched && !string.Equals(lineText, "leased", StringComparison.OrdinalIgnoreCase))
            {
                error = "the 2703 line must be switched or leased, not '" + lineText + "'.";
                return false;
            }

            Tcu2703Group g = new Tcu2703Group
            {
                Kind = kind,
                Lines = lines,
                FirstPort = port,
                ListenAddress = listen,
                MilliBitsPerSecond = (long)(speed * 1000),
                Switched = switched,
            };
            try
            {
                g.Validate();
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                return false;
            }

            group = g;
            return true;
        }
    }

    /// <summary>Opens a 2703's telnet ports or TCP line ends and passes its problems to the machine.</summary>
    public sealed class S370Tcu2703Service : IS370HostService, IS370ProblemSource
    {
        private readonly TelnetTerminalPort?[] _ports;
        private readonly TcpLineStation?[] _lineEnds;

        /// <summary>Wrap a line set.</summary>
        /// <param name="tcu">The line set.</param>
        /// <param name="ports">The telnet port of each line, or nulls.</param>
        /// <param name="lineEnds">The TCP line end of each binary synchronous line, or nulls.</param>
        /// <param name="name">Name for messages.</param>
        public S370Tcu2703Service(Ibm2703 tcu, TelnetTerminalPort?[] ports, TcpLineStation?[] lineEnds, string name)
        {
            ArgumentNullException.ThrowIfNull(tcu);
            ArgumentNullException.ThrowIfNull(ports);
            ArgumentNullException.ThrowIfNull(lineEnds);
            Tcu = tcu;
            _ports = ports;
            _lineEnds = lineEnds;
            Name = name;
        }

        /// <inheritdoc/>
        public event S370ProblemReported? ProblemReported;

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>Gets the line set.</summary>
        public Ibm2703 Tcu { get; }

        /// <summary>The port a line's terminal or TCP line end listens on, or -1.</summary>
        /// <param name="line">The line.</param>
        /// <returns>The port.</returns>
        public int PortOf(int line) => _ports[line]?.Port ?? _lineEnds[line]?.Port ?? -1;

        /// <inheritdoc/>
        public void Start()
        {
            Tcu.Problem += OnProblem;
            if (Tcu.LastProblem.Length != 0) OnProblem(Tcu.LastProblem);
            for (int i = 0; i < _ports.Length; i++)
            {
                if (_ports[i] == null) continue;
                try
                {
                    _ports[i]!.Start();
                }
                catch (SocketException ex)
                {
                    OnProblem("the terminal of line " + i.ToString(CultureInfo.InvariantCulture) + " cannot listen: " + ex.Message);
                }
            }

            for (int i = 0; i < _lineEnds.Length; i++)
            {
                if (_lineEnds[i] == null) continue;
                try
                {
                    _lineEnds[i]!.Start();
                }
                catch (SocketException ex)
                {
                    OnProblem("the TCP line end of line " + i.ToString(CultureInfo.InvariantCulture) + " cannot listen: " + ex.Message);
                }
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Tcu.Problem -= OnProblem;
            for (int i = 0; i < _ports.Length; i++) _ports[i]?.Dispose();
            for (int i = 0; i < _lineEnds.Length; i++) _lineEnds[i]?.Dispose();
        }

        /// <summary>The lines in plain words, one per line of text.</summary>
        /// <param name="firstAddress">The first line's device address.</param>
        /// <returns>The text.</returns>
        public string Status(ushort firstAddress)
        {
            StringBuilder s = new StringBuilder();
            s.Append("IBM 2703 at ").Append(firstAddress.ToString("X3", CultureInfo.InvariantCulture)).Append(": ")
                .Append(Tcu.Group.Kind).Append(", ").Append((Tcu.Group.Speed / 1000m).ToString(CultureInfo.InvariantCulture)).Append(" bits a second, ")
                .Append(Tcu.Group.Switched ? "switched" : "leased").Append(" lines");
            if (Tcu.LastProblem.Length != 0) s.Append("; last thing not built: ").Append(Tcu.LastProblem);
            s.AppendLine();
            for (int i = 0; i < Tcu.LineCount; i++)
            {
                Tcu2703Line line = Tcu.Line(i);
                s.Append("  ").Append((firstAddress + i).ToString("X3", CultureInfo.InvariantCulture))
                    .Append(" command ").Append(line.Command)
                    .Append(", enable ").Append(line.Enabled ? "on" : "off")
                    .Append(", DTR ").Append(line.Line.DataTerminalReady ? "on" : "off")
                    .Append(", DSR ").Append(line.Line.DataSetReady ? "on" : "off")
                    .Append(", sense ").Append(line.SenseByte.ToString("X2", CultureInfo.InvariantCulture));
                if (Tcu.Group.Kind != Tcu2703LineKind.Teletype) s.Append(", ").Append(line.TextMode ? "text" : "control").Append(" mode");
                if (Tcu.Group.Kind == Tcu2703LineKind.BinarySynchronous)
                {
                    s.Append(line.CharacterPhase ? ", in character phase" : ", hunting for sync");
                    if (line.TransparentMode) s.Append(", transparent");
                    s.Append(", TCP ");
                }
                else
                {
                    s.Append(", telnet ");
                }

                string? target = _lineEnds[i]?.CallTarget;
                if (target != null) s.Append("calls ").Append(target);
                else s.Append(PortOf(i) < 0 ? "-" : PortOf(i).ToString(CultureInfo.InvariantCulture));
                if (line.CharactersWithoutCommand != 0) s.Append(", ").Append(line.CharactersWithoutCommand.ToString(CultureInfo.InvariantCulture)).Append(" characters came with no command");
                s.AppendLine();
            }

            return s.ToString();
        }

        /// <summary>Report with this service's name.</summary>
        private void OnProblem(string message) => ProblemReported?.Invoke(Name + ": " + message);
    }
}
