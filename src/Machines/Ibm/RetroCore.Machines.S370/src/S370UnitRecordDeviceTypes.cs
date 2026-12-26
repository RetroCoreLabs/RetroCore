//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using RetroCore.Devices.S370.UnitRecord;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The card reader types of the device list: the 2540 reader (type <c>2540R</c>) and the 3505
    /// (type <c>3505</c>), from <c>RetroCore.Devices.S370.UnitRecord</c>, clocked on the machine's
    /// scheduler.
    /// </summary>
    /// <remarks>
    /// <para>Entry text: <c>2540R:ADDRESS[:DECK[:FORMAT]]</c> and
    /// <c>3505:ADDRESS[:DECK[:FORMAT[:PORT[:LISTEN[:MODEL]]]]]</c>. DECK is a host file put in the
    /// hopper, or <c>*</c> for an empty hopper; FORMAT is <c>text</c> (one line per card,
    /// translated to EBCDIC with code page 037; the default) or <c>binary</c> (80-byte EBCDIC
    /// cards). A deck is handed to the reader with the end-of-file and start keys pressed, and
    /// the reader takes it at its first scheduler tick (when the machine runs), so the program
    /// reads it and then sees end of file.</para>
    /// <para>The 3505 can also take decks over a TCP port (<see cref="S370CardReaderSocket"/>):
    /// PORT is <c>none</c> (the default) or 0-65535 (0 = any free port), LISTEN is the IPv4
    /// address to listen on (127.0.0.1, the default, or 0.0.0.0 for every address), both decks
    /// over the port take FORMAT and end of file. The port opens the first time the machine runs,
    /// like the 3270's own server; a port that cannot be opened is reported in the machine's
    /// <c>Problems</c>. MODEL is B1 or B2 (GA21-9124-5 page 96), B2 when left out - a chosen
    /// default.</para>
    /// </remarks>
    public sealed class S370CardReaderDeviceType : IS370DeviceType, IS370DeviceTypeValueCounts
    {
        /// <summary>Type name of the 2540 reader side.</summary>
        public const string Name2540R = "2540R";

        /// <summary>Type name of the 3505.</summary>
        public const string Name3505 = "3505";

        /// <summary>Format value: one text line per card.</summary>
        public const string TextFormat = "text";

        /// <summary>Format value: 80-byte EBCDIC card images.</summary>
        public const string BinaryFormat = "binary";

        /// <summary>Port value: no TCP deck port.</summary>
        public const string NoPort = "none";

        /// <summary>The listen address when the entry leaves it out: this computer only. A chosen default.</summary>
        public const string DefaultListen = "127.0.0.1";

        /// <summary>The 3505 model when the entry leaves it out: B2. A chosen default.</summary>
        public const string DefaultModel = "B2";

        /// <summary>The values a 2540 reader entry takes.</summary>
        public const string Declaration2540R = "address:Device address (3 hex digits, such as 00C):text"
            + ";deck:Card deck file put in the hopper (* for an empty hopper):text"
            + ";format:Deck format (text, one line per card, or binary, 80-byte cards):text";

        /// <summary>The values a 3505 entry takes.</summary>
        public const string Declaration3505 = Declaration2540R
            + ";port:TCP port that takes decks (none, or 0-65535):text"
            + ";listen:Listen address of the deck port (IPv4, 127.0.0.1 for this computer only):text"
            + ";model:3505 model (B1 or B2):text";

        /// <summary>The machine time the reader reads.</summary>
        private readonly S370UnitRecordClock _clock;

        /// <summary>How file fields become full paths.</summary>
        private readonly S370HostFiles _files;

        /// <summary>True for the 3505, false for the 2540 reader.</summary>
        private readonly bool _is3505;

        /// <summary>Make the type.</summary>
        /// <param name="is3505">True for the 3505, false for the 2540 reader.</param>
        /// <param name="clock">The machine time in nanoseconds.</param>
        /// <param name="files">How file fields become full paths.</param>
        public S370CardReaderDeviceType(bool is3505, S370UnitRecordClock clock, S370HostFiles files)
        {
            ArgumentNullException.ThrowIfNull(clock);
            ArgumentNullException.ThrowIfNull(files);
            _is3505 = is3505;
            _clock = clock;
            _files = files;
        }

        /// <inheritdoc/>
        public string Name => _is3505 ? Name3505 : Name2540R;

        /// <inheritdoc/>
        public string Description => _is3505
            ? "IBM 3505 card reader (deck from a host file or a TCP port)"
            : "IBM 2540 card reader side on a 2821 control unit (deck from a host file)";

        /// <inheritdoc/>
        public string ParameterDeclaration => _is3505 ? Declaration3505 : Declaration2540R;

        /// <inheritdoc/>
        public bool AcceptsValueCount(int count) => count >= 1 && count <= (_is3505 ? 6 : 3);

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error)
        {
            if (!S370UnitRecordValues.CheckFormat(entry.ValueOr(2, TextFormat), out error)) return false;
            if (_is3505)
            {
                string port = entry.ValueOr(3, NoPort);
                if (!string.Equals(port, NoPort, StringComparison.OrdinalIgnoreCase)
                    && (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out int p) || p > 65535))
                {
                    error = "the deck port must be none or a TCP port from 0 to 65535, not '" + port + "'.";
                    return false;
                }

                string listen = entry.ValueOr(4, DefaultListen);
                if (!IPAddress.TryParse(listen, out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetwork)
                {
                    error = "the listen address must be an IPv4 address such as 127.0.0.1, not '" + listen + "'.";
                    return false;
                }

                string model = entry.ValueOr(5, DefaultModel);
                if (!string.Equals(model, "B1", StringComparison.OrdinalIgnoreCase) && !string.Equals(model, "B2", StringComparison.OrdinalIgnoreCase))
                {
                    error = "the 3505 model must be B1 or B2, not '" + model + "'.";
                    return false;
                }
            }

            return _files.CheckInput(entry.ValueOr(1, S370HostFiles.NoFile), out error);
        }

        /// <inheritdoc/>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            S370CardReaderBase reader = _is3505
                ? new S370CardReader3505(string.Equals(entry.ValueOr(5, DefaultModel), "B1", StringComparison.OrdinalIgnoreCase)
                    ? S370CardReader3505Model.B1 : S370CardReader3505Model.B2, _clock)
                : new S370CardReader2540(_clock);
            bool binary = string.Equals(entry.ValueOr(2, TextFormat), BinaryFormat, StringComparison.OrdinalIgnoreCase);

            string deck = entry.ValueOr(1, S370HostFiles.NoFile);
            if (!S370HostFiles.IsNone(deck))
            {
                // Handed over like a deck from the TCP port: taken on the machine thread at the
                // reader's first tick, after the reader is on its channel, with the end-of-file
                // and start keys pressed (the run-in needs the channel connection).
                string path = _files.Resolve(deck);
                List<byte[]> cards = binary ? S370CardDeck.FromBinaryFile(path) : S370CardDeck.FromTextFile(path, reader.CodePage);
                reader.QueueHostDeck(cards, true, true);
            }

            IS370HostService? service = null;
            string port = entry.ValueOr(3, NoPort);
            if (_is3505 && !string.Equals(port, NoPort, StringComparison.OrdinalIgnoreCase))
            {
                S370CardReaderSocket socket = new S370CardReaderSocket(reader,
                    int.Parse(port, NumberStyles.None, CultureInfo.InvariantCulture),
                    binary ? S370CardDeckFormat.Binary : S370CardDeckFormat.Text,
                    IPAddress.Parse(entry.ValueOr(4, DefaultListen)));
                service = new S370CardReaderPortService(socket, "Card reader port for " + entry.AddressText);
            }

            return new S370InstalledDevice(entry, reader, null, reader, service, null, null);
        }
    }

    /// <summary>
    /// The card punch types of the device list: the 2540 punch (type <c>2540P</c>) and the 3525
    /// (type <c>3525</c>), clocked on the machine's scheduler.
    /// </summary>
    /// <remarks>
    /// Entry text: <c>2540P:ADDRESS[:FILE[:FORMAT]]</c> and <c>3525:ADDRESS[:FILE[:FORMAT[:MODEL]]]</c>.
    /// FILE is the host file every punched card is written to (made or emptied when the device
    /// is built), or <c>*</c> for none; FORMAT is <c>text</c> (default) or <c>binary</c>; MODEL is
    /// P1, P2 or P3 (GA21-9124-5 page 96), P3 when left out - a chosen default. With a file, the
    /// punch gets <see cref="S370CardPunchDeviceType.BlankCards"/> blank cards and its start key
    /// is pressed the first time the machine runs (the run-in needs the channel and machine
    /// time); without one it stays not ready.
    /// </remarks>
    public sealed class S370CardPunchDeviceType : IS370DeviceType, IS370DeviceTypeValueCounts
    {
        /// <summary>Type name of the 2540 punch side.</summary>
        public const string Name2540P = "2540P";

        /// <summary>Type name of the 3525.</summary>
        public const string Name3525 = "3525";

        /// <summary>The 3525 model when the entry leaves it out: P3. A chosen default.</summary>
        public const string DefaultModel = "P3";

        /// <summary>
        /// Blank cards put in a punch with an output file: one million. A chosen number, so a
        /// host punch does not run out in any normal run; the punch goes not ready when it does.
        /// </summary>
        public const int BlankCards = 1_000_000;

        /// <summary>The values a 2540 punch entry takes.</summary>
        public const string Declaration2540P = "address:Device address (3 hex digits, such as 00D):text"
            + ";file:Output file for the punched cards (* for none):text"
            + ";format:Output format (text, one line per card, or binary, 80-byte cards):text";

        /// <summary>The values a 3525 entry takes.</summary>
        public const string Declaration3525 = Declaration2540P + ";model:3525 model (P1, P2 or P3):text";

        /// <summary>The machine time the punch reads.</summary>
        private readonly S370UnitRecordClock _clock;

        /// <summary>How file fields become full paths.</summary>
        private readonly S370HostFiles _files;

        /// <summary>True for the 3525, false for the 2540 punch.</summary>
        private readonly bool _is3525;

        /// <summary>Make the type.</summary>
        /// <param name="is3525">True for the 3525, false for the 2540 punch.</param>
        /// <param name="clock">The machine time in nanoseconds.</param>
        /// <param name="files">How file fields become full paths.</param>
        public S370CardPunchDeviceType(bool is3525, S370UnitRecordClock clock, S370HostFiles files)
        {
            ArgumentNullException.ThrowIfNull(clock);
            ArgumentNullException.ThrowIfNull(files);
            _is3525 = is3525;
            _clock = clock;
            _files = files;
        }

        /// <inheritdoc/>
        public string Name => _is3525 ? Name3525 : Name2540P;

        /// <inheritdoc/>
        public string Description => _is3525
            ? "IBM 3525 card punch (punched cards to a host file)"
            : "IBM 2540 card punch side on a 2821 control unit (punched cards to a host file)";

        /// <inheritdoc/>
        public string ParameterDeclaration => _is3525 ? Declaration3525 : Declaration2540P;

        /// <inheritdoc/>
        public bool AcceptsValueCount(int count) => count >= 1 && count <= (_is3525 ? 4 : 3);

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error)
        {
            if (!S370UnitRecordValues.CheckFormat(entry.ValueOr(2, S370CardReaderDeviceType.TextFormat), out error)) return false;
            if (_is3525 && !TryModel(entry.ValueOr(3, DefaultModel), out _))
            {
                error = "the 3525 model must be P1, P2 or P3, not '" + entry.ValueOr(3, DefaultModel) + "'.";
                return false;
            }

            return _files.CheckOutput(entry.ValueOr(1, S370HostFiles.NoFile), out error);
        }

        /// <inheritdoc/>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            S370CardPunchBase punch;
            if (_is3525)
            {
                TryModel(entry.ValueOr(3, DefaultModel), out S370CardPunch3525Model model);
                punch = new S370CardPunch3525(model, _clock);
            }
            else
            {
                punch = new S370CardPunch2540(_clock);
            }

            string file = entry.ValueOr(1, S370HostFiles.NoFile);
            IS370HostService? service = null;
            if (!S370HostFiles.IsNone(file))
            {
                bool binary = string.Equals(entry.ValueOr(2, S370CardReaderDeviceType.TextFormat), S370CardReaderDeviceType.BinaryFormat, StringComparison.OrdinalIgnoreCase);
                punch.AttachOutput(_files.Resolve(file), binary ? S370PunchOutputFormat.Binary : S370PunchOutputFormat.Text);
                punch.LoadBlankCards(BlankCards);
                service = new S370PunchStartService(punch, "Start key of the punch at " + entry.AddressText);
            }

            // The machine closes the output file when the device goes away.
            return new S370InstalledDevice(entry, punch, null, punch, service, null, punch);
        }

        /// <summary>Read a 3525 model name.</summary>
        /// <param name="text">P1, P2 or P3.</param>
        /// <param name="model">The model.</param>
        /// <returns>True when known.</returns>
        private static bool TryModel(string text, out S370CardPunch3525Model model)
        {
            model = S370CardPunch3525Model.P3;
            if (string.Equals(text, "P1", StringComparison.OrdinalIgnoreCase)) model = S370CardPunch3525Model.P1;
            else if (string.Equals(text, "P2", StringComparison.OrdinalIgnoreCase)) model = S370CardPunch3525Model.P2;
            else if (!string.Equals(text, "P3", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }
    }

    /// <summary>
    /// The line printer types of the device list: the 1403 (type <c>1403</c>) and the 3211 (type
    /// <c>3211</c>), clocked on the machine's scheduler.
    /// </summary>
    /// <remarks>
    /// Entry text: <c>1403:ADDRESS[:FILE[:MODEL[:PORT[:LISTEN]]]]</c> and
    /// <c>3211:ADDRESS[:FILE[:PORT[:LISTEN]]]</c>. FILE is the
    /// host text file the paper is written to (made or emptied when the device is built; a space
    /// is a new line, an overprint starts with CR, a new form with FF), or <c>*</c> for none.
    /// With a file the printer's start key is pressed when it is built, so it is ready; without
    /// one it stays not ready (intervention required). MODEL of a 1403 is 2, 3, N1 or 7
    /// (GA24-3312-9 page 31), N1 when left out - a chosen default.
    /// <para>PORT is <c>none</c> (the default) or 0-65535 (0 = any free port): the paper is then also
    /// sent to one client on that TCP port, as Hercules does with a printer defined as
    /// <c>sockdev</c> (<see cref="S370PrinterSocket"/>). With a port the printer is ready only while
    /// a client is connected, with or without a file. LISTEN is the IPv4 address to listen on
    /// (127.0.0.1, the default, or 0.0.0.0 for every address). The port opens the first time the
    /// machine runs; a port that cannot be opened is reported in the machine's <c>Problems</c>.</para>
    /// </remarks>
    public sealed class S370PrinterDeviceType : IS370DeviceType, IS370DeviceTypeValueCounts
    {
        /// <summary>Type name of the 1403.</summary>
        public const string Name1403 = "1403";

        /// <summary>Type name of the 3211.</summary>
        public const string Name3211 = "3211";

        /// <summary>The 1403 model when the entry leaves it out: N1. A chosen default.</summary>
        public const string DefaultModel = "N1";

        /// <summary>The values a 3211 entry takes.</summary>
        public const string Declaration3211 = DeclarationBase + DeclarationPort;

        /// <summary>The values a 1403 entry takes.</summary>
        public const string Declaration1403 = DeclarationBase + ";model:1403 model (2, 3, N1 or 7):text" + DeclarationPort;

        /// <summary>Address and file, the values every printer entry starts with.</summary>
        private const string DeclarationBase = "address:Device address (3 hex digits, such as 00E):text"
            + ";file:Output file for the paper (* for none):text";

        /// <summary>The TCP port values, last in every printer entry.</summary>
        private const string DeclarationPort = ";port:TCP port the paper is sent to, as a Hercules sockdev printer (none, or 0-65535):text"
            + ";listen:Listen address of the printer port (IPv4, 127.0.0.1 for this computer only):text";

        /// <summary>The machine time the printer reads.</summary>
        private readonly S370UnitRecordClock _clock;

        /// <summary>How file fields become full paths.</summary>
        private readonly S370HostFiles _files;

        /// <summary>True for the 3211, false for the 1403.</summary>
        private readonly bool _is3211;

        /// <summary>Make the type.</summary>
        /// <param name="is3211">True for the 3211, false for the 1403.</param>
        /// <param name="clock">The machine time in nanoseconds.</param>
        /// <param name="files">How file fields become full paths.</param>
        public S370PrinterDeviceType(bool is3211, S370UnitRecordClock clock, S370HostFiles files)
        {
            ArgumentNullException.ThrowIfNull(clock);
            ArgumentNullException.ThrowIfNull(files);
            _is3211 = is3211;
            _clock = clock;
            _files = files;
        }

        /// <inheritdoc/>
        public string Name => _is3211 ? Name3211 : Name1403;

        /// <inheritdoc/>
        public string Description => _is3211
            ? "IBM 3211 printer (paper to a host text file or a TCP port)"
            : "IBM 1403 printer on a 2821 control unit (paper to a host text file or a TCP port)";

        /// <inheritdoc/>
        public string ParameterDeclaration => _is3211 ? Declaration3211 : Declaration1403;

        /// <inheritdoc/>
        public bool AcceptsValueCount(int count) => count >= 1 && count <= (_is3211 ? 4 : 5);

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error)
        {
            if (!_is3211 && !TryModel(entry.ValueOr(2, DefaultModel), out _))
            {
                error = "the 1403 model must be 2, 3, N1 or 7, not '" + entry.ValueOr(2, DefaultModel) + "'.";
                return false;
            }

            int portAt = _is3211 ? 2 : 3;
            string port = entry.ValueOr(portAt, S370CardReaderDeviceType.NoPort);
            if (!string.Equals(port, S370CardReaderDeviceType.NoPort, StringComparison.OrdinalIgnoreCase)
                && (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out int p) || p > 65535))
            {
                error = "the printer port must be none or a TCP port from 0 to 65535, not '" + port + "'.";
                return false;
            }

            string listen = entry.ValueOr(portAt + 1, S370CardReaderDeviceType.DefaultListen);
            if (!IPAddress.TryParse(listen, out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            {
                error = "the listen address must be an IPv4 address such as 127.0.0.1, not '" + listen + "'.";
                return false;
            }

            return _files.CheckOutput(entry.ValueOr(1, S370HostFiles.NoFile), out error);
        }

        /// <inheritdoc/>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            string file = entry.ValueOr(1, S370HostFiles.NoFile);
            bool hasFile = !S370HostFiles.IsNone(file);

            // A port makes the printer a Hercules-style sockdev printer: ready only while a client
            // is connected, so the start key is left to the client's connect.
            string port = entry.ValueOr(_is3211 ? 2 : 3, S370CardReaderDeviceType.NoPort);
            S370PrinterSocket? socket = null;
            IS370HostService? service = null;
            if (!string.Equals(port, S370CardReaderDeviceType.NoPort, StringComparison.OrdinalIgnoreCase))
            {
                socket = new S370PrinterSocket(int.Parse(port, NumberStyles.None, CultureInfo.InvariantCulture),
                    IPAddress.Parse(entry.ValueOr(_is3211 ? 3 : 4, S370CardReaderDeviceType.DefaultListen)));
                service = new S370PrinterPortService(socket, "Printer port for " + entry.AddressText, entry.AddressText, _is3211 ? "3211" : "1403");
            }

            if (_is3211)
            {
                S370Printer3211 printer = new S370Printer3211(_clock);
                if (hasFile)
                {
                    printer.Output.Attach(_files.Resolve(file));
                }

                if (socket != null)
                {
                    printer.AttachSocket(socket);
                }
                else if (hasFile)
                {
                    // The start key raises device end only (no machine time needed), so it can be
                    // pressed before the printer is on its channel.
                    printer.PressStart();
                }

                return new S370InstalledDevice(entry, printer, null, printer, service, null, printer);
            }

            TryModel(entry.ValueOr(2, DefaultModel), out S370Printer1403Model model);
            S370Printer1403 p1403 = new S370Printer1403(model, _clock);
            if (hasFile)
            {
                p1403.Output.Attach(_files.Resolve(file));
            }

            if (socket != null)
            {
                p1403.AttachSocket(socket);
            }
            else if (hasFile)
            {
                p1403.PressStart();
            }

            return new S370InstalledDevice(entry, p1403, null, p1403, service, null, p1403);
        }

        /// <summary>Read a 1403 model name.</summary>
        /// <param name="text">2, 3, N1 or 7.</param>
        /// <param name="model">The model.</param>
        /// <returns>True when known.</returns>
        private static bool TryModel(string text, out S370Printer1403Model model)
        {
            model = S370Printer1403Model.ModelN1;
            if (text == "2") model = S370Printer1403Model.Model2;
            else if (text == "3") model = S370Printer1403Model.Model3;
            else if (text == "7") model = S370Printer1403Model.Model7;
            else if (!string.Equals(text, "N1", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }
    }

    /// <summary>Checks shared by the unit-record types.</summary>
    internal static class S370UnitRecordValues
    {
        /// <summary>Check a format value: text or binary.</summary>
        /// <param name="format">The value.</param>
        /// <param name="error">What is wrong, in plain words.</param>
        /// <returns>True when valid.</returns>
        public static bool CheckFormat(string format, out string error)
        {
            if (string.Equals(format, S370CardReaderDeviceType.TextFormat, StringComparison.OrdinalIgnoreCase)
                || string.Equals(format, S370CardReaderDeviceType.BinaryFormat, StringComparison.OrdinalIgnoreCase))
            {
                error = string.Empty;
                return true;
            }

            error = "the format must be text or binary, not '" + format + "'.";
            return false;
        }
    }

    /// <summary>A 3505's TCP deck port as a host service of the machine: opens with the machine's first run, closes with it.</summary>
    public sealed class S370CardReaderPortService : IS370HostService, IS370ProblemSource
    {
        /// <summary>The port.</summary>
        private readonly S370CardReaderSocket _socket;

        /// <summary>Wrap a deck port.</summary>
        /// <param name="socket">The port, not started.</param>
        /// <param name="name">Name for messages.</param>
        public S370CardReaderPortService(S370CardReaderSocket socket, string name)
        {
            ArgumentNullException.ThrowIfNull(socket);
            _socket = socket;
            Name = name;

            // Raised on the port's connection thread; passed on with the service's name.
            _socket.DeckRefused += OnDeckRefused;
        }

        /// <inheritdoc/>
        public event S370ProblemReported? ProblemReported;

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>Gets the deck port.</summary>
        public S370CardReaderSocket Socket => _socket;

        /// <inheritdoc/>
        /// <exception cref="InvalidOperationException">The port cannot be opened (its inner exception is the <see cref="SocketException"/>).</exception>
        public void Start() => _socket.Start();

        /// <inheritdoc/>
        public void Dispose() => _socket.Dispose();

        /// <summary>The port refused a deck: report it with this service's name.</summary>
        /// <param name="message">Why, in plain words.</param>
        private void OnDeckRefused(string message) => ProblemReported?.Invoke(Name + ": " + message);
    }

    /// <summary>A printer's TCP port as a host service of the machine: opens with the machine's first run, closes with it.</summary>
    public sealed class S370PrinterPortService : IS370HostService, IS370ProblemSource
    {
        /// <summary>The port.</summary>
        private readonly S370PrinterSocket _socket;

        /// <summary>Wrap a printer port.</summary>
        /// <param name="socket">The port, not started.</param>
        /// <param name="name">Name for messages.</param>
        /// <param name="address">The printer's device address, as the device list writes it.</param>
        /// <param name="kind">The printer type: 1403 or 3211.</param>
        public S370PrinterPortService(S370PrinterSocket socket, string name, string address, string kind)
        {
            ArgumentNullException.ThrowIfNull(socket);
            _socket = socket;
            Name = name;
            Address = address;
            Kind = kind;

            // Raised on the port's threads or the machine thread; passed on with the service's name.
            _socket.Problem += OnProblem;
        }

        /// <inheritdoc/>
        public event S370ProblemReported? ProblemReported;

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>Gets the printer port.</summary>
        public S370PrinterSocket Socket => _socket;
        /// <summary>Gets the printer's device address, as the device list writes it (for example 00E).</summary>
        public string Address { get; }

        /// <summary>Gets the printer type: 1403 or 3211.</summary>
        public string Kind { get; }

        /// <summary>
        /// Every printer TCP port among a machine's installed devices, in device-list order, for the
        /// Printer ports window. A printer with no port (port "none") is not listed.
        /// </summary>
        /// <param name="installed">The machine's installed devices.</param>
        /// <returns>The printer port services.</returns>
        public static List<S370PrinterPortService> Of(IReadOnlyList<S370InstalledDevice> installed)
        {
            ArgumentNullException.ThrowIfNull(installed);
            var ports = new List<S370PrinterPortService>();
            for (int i = 0; i < installed.Count; i++)
            {
                if (installed[i].Service is S370PrinterPortService port)
                {
                    ports.Add(port);
                }
            }

            return ports;
        }

        /// <inheritdoc/>
        /// <exception cref="InvalidOperationException">The port cannot be opened (its inner exception is the <see cref="SocketException"/>).</exception>
        public void Start() => _socket.Start();

        /// <inheritdoc/>
        public void Dispose() => _socket.Dispose();

        /// <summary>The port had a problem: report it with this service's name.</summary>
        /// <param name="message">What happened, in plain words.</param>
        private void OnProblem(string message) => ProblemReported?.Invoke(Name + ": " + message);
    }

    /// <summary>
    /// Presses a card punch's start key the first time the machine runs: the run-in feeds two
    /// cards and gives device end later in machine time, which needs the punch on its channel.
    /// </summary>
    public sealed class S370PunchStartService : IS370HostService
    {
        /// <summary>The punch.</summary>
        private readonly S370CardPunchBase _punch;

        /// <summary>Wrap a punch.</summary>
        /// <param name="punch">The punch, with blank cards loaded.</param>
        /// <param name="name">Name for messages.</param>
        public S370PunchStartService(S370CardPunchBase punch, string name)
        {
            ArgumentNullException.ThrowIfNull(punch);
            _punch = punch;
            Name = name;
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public void Start() => _punch.PressStart();

        /// <inheritdoc/>
        /// <remarks>Nothing to stop: the machine closes the punch's output file itself.</remarks>
        public void Dispose()
        {
        }
    }
}
