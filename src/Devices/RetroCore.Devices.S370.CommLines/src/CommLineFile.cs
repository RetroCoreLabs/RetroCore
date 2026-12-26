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

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// The file that gives a 3705 its lines. Blank lines and lines that begin with <c>#</c> are
    /// skipped; <c>clocks</c> gives the speeds of the scanner's business machine clocks, and each
    /// <c>line</c> an interface address and its settings (<see cref="Help"/>).
    /// </summary>
    public sealed class CommLineFile
    {
        private readonly SortedDictionary<int, CommLineSettings> _lines = new SortedDictionary<int, CommLineSettings>();
        private int[] _clocks = { 600 };

        /// <summary>The form of the file, for help texts.</summary>
        public const string Help =
            "clocks SPEED[,SPEED...]   business machine clocks, 1 to 4 (default 600)\n"
            + "line ADDRESS [NAME=VALUE ...]   a line at an interface address (3 hex digits, such as 020)\n"
            + "  speed=9600            bits a second of the modem's clock\n"
            + "  modem=leased          leased or switched\n"
            + "  turnaround=10         milliseconds from request to send to clear to send\n"
            + "  station=none          none, 3274 (SDLC station in this program), tcp (the line's bits as records)\n"
            + "                        or hdlc (an SDLC line's frames as byte-stuffed HDLC frames, as nd100x --hdlc)\n"
            + "  address=C1            SDLC address of the 3274 (2 hex digits)\n"
            + "  id=00000              terminal identification of the 3274 (5 hex digits)\n"
            + "  nrzi=off              on or off, for the 3274 and for hdlc\n"
            + "  lus=0                 display LUs of the 3274's SNA side, 1 to 32 (0: none)\n"
            + "  model=2               3278 model of those displays, 2 to 5\n"
            + "  port=0                TCP port to listen on (0 takes a free one)\n"
            + "  listen=127.0.0.1      TCP address to listen on\n"
            + "  call=HOST:PORT        for tcp and hdlc: call the far end there instead of listening,\n"
            + "                        again every second while it is not there (two machines: one listens, one calls)";

        /// <summary>Gets the business machine clocks, lowest speed first.</summary>
        public ReadOnlySpan<int> Clocks => _clocks;

        /// <summary>Gets the lines by interface address.</summary>
        public IReadOnlyDictionary<int, CommLineSettings> Lines => _lines;

        /// <summary>Read a file's text.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The lines.</returns>
        /// <exception cref="FormatException">When something in it is wrong; the message names the line.</exception>
        public static CommLineFile Parse(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            CommLineFile file = new CommLineFile();
            string[] rows = text.Split('\n');
            for (int i = 0; i < rows.Length; i++)
            {
                string[] words = rows[i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0 || words[0][0] == '#') continue;
                try
                {
                    if (words[0] == "clocks" && words.Length == 2) file._clocks = ParseClocks(words[1]);
                    else if (words[0] == "line" && words.Length >= 2) file.AddLine(words);
                    else throw new FormatException("'" + words[0] + "' is not 'clocks SPEED,...' or 'line ADDRESS ...'.");
                }
                catch (FormatException ex)
                {
                    throw new FormatException("line " + (i + 1).ToString(CultureInfo.InvariantCulture) + ": " + ex.Message, ex);
                }
            }

            return file;
        }

        /// <summary>Add a line.</summary>
        /// <param name="address">Its interface address.</param>
        /// <param name="settings">Its settings.</param>
        /// <exception cref="FormatException">The address is not one, or is there already.</exception>
        public void Add(int address, CommLineSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);

            // Scanner 1, LIB positions 1 to 6 (SY27-0107-6 page B-280): 020 to 07F.
            if (address < 0x020 || address > 0x07F) throw new FormatException("the interface address must be 020 to 07F.");
            if (!_lines.TryAdd(address, settings)) throw new FormatException("the interface address is there twice.");
        }

        private static int[] ParseClocks(string text)
        {
            string[] parts = text.Split(',');
            if (parts.Length > 4) throw new FormatException("a scanner has at most four business machine clocks.");
            int[] clocks = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) clocks[i] = Number("clock", parts[i], 45, 2400);
            Array.Sort(clocks);
            return clocks;
        }

        private static int Number(string name, string text, int low, int high)
        {
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= low && value <= high) return value;
            throw new FormatException(name + " must be a number from " + low.ToString(CultureInfo.InvariantCulture)
                + " to " + high.ToString(CultureInfo.InvariantCulture) + ", not '" + text + "'.");
        }

        private static uint Hex(string name, string text, int digits)
        {
            if (text.Length == digits && uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint value)) return value;
            throw new FormatException(name + " must be " + digits.ToString(CultureInfo.InvariantCulture) + " hexadecimal digits, not '" + text + "'.");
        }

        private static bool Choice(string name, string text, string off, string on)
        {
            if (text == on) return true;
            if (text == off) return false;
            throw new FormatException(name + " must be " + off + " or " + on + ", not '" + text + "'.");
        }

        private static CommLineStationKind Station(string text)
        {
            switch (text)
            {
                case "none": return CommLineStationKind.None;
                case "3274": return CommLineStationKind.Ibm3274;
                case "tcp": return CommLineStationKind.Tcp;
                case "hdlc": return CommLineStationKind.Hdlc;
                default: throw new FormatException("station must be none, 3274, tcp or hdlc, not '" + text + "'.");
            }
        }

        private void AddLine(string[] words)
        {
            int address = (int)Hex("the interface address", words[1], 3);

            CommLineSettings defaults = new CommLineSettings();
            int speed = defaults.BitsPerSecond;
            int turnaround = (int)(defaults.TurnaroundNanoseconds / 1_000_000);
            int port = 0;
            bool switched = false;
            bool nrzi = false;
            int units = 0;
            int model = defaults.DisplayModel;
            uint station = defaults.StationAddress;
            uint id = 0;
            string listen = defaults.ListenAddress;
            string? callHost = null;
            int callPort = 0;
            CommLineStationKind kind = CommLineStationKind.None;
            for (int i = 2; i < words.Length; i++)
            {
                int equals = words[i].IndexOf('=');
                if (equals < 0) throw new FormatException("'" + words[i] + "' is not NAME=VALUE.");
                string name = words[i].Substring(0, equals);
                string value = words[i].Substring(equals + 1);
                switch (name)
                {
                    case "speed": speed = Number(name, value, 50, 56_000); break;
                    case "modem": switched = Choice(name, value, "leased", "switched"); break;
                    case "turnaround": turnaround = Number(name, value, 0, 10_000); break;
                    case "station": kind = Station(value); break;
                    case "address": station = Hex(name, value, 2); break;
                    case "id": id = Hex(name, value, 5); break;
                    case "nrzi": nrzi = Choice(name, value, "off", "on"); break;
                    case "lus": units = Number(name, value, 0, 32); break;
                    case "model": model = Number(name, value, 2, 5); break;
                    case "port": port = Number(name, value, 0, 65535); break;
                    case "listen":
                        if (!IPAddress.TryParse(value, out _)) throw new FormatException("listen must be an IP address, not '" + value + "'.");
                        listen = value;
                        break;
                    case "call":
                        int colon = value.LastIndexOf(':');
                        if (colon <= 0) throw new FormatException("call must be HOST:PORT, not '" + value + "'.");
                        callHost = value.Substring(0, colon);
                        callPort = Number("the port of call", value.Substring(colon + 1), 1, 65535);
                        break;
                    default: throw new FormatException("a line has no setting '" + name + "'.");
                }
            }

            if (units > 0 && kind != CommLineStationKind.Ibm3274) throw new FormatException("lus is for station=3274.");
            if (station is 0x00 or 0xFF) throw new FormatException("address 00 and FF are not for a 3274.");
            if (callHost != null && kind != CommLineStationKind.Tcp && kind != CommLineStationKind.Hdlc) throw new FormatException("call is for station=tcp or station=hdlc.");
            if (callHost != null && port != 0) throw new FormatException("a line that calls does not listen: give call or port, not both.");
            CommLineSettings settings = new CommLineSettings
            {
                BitsPerSecond = speed,
                Switched = switched,
                TurnaroundNanoseconds = turnaround * 1_000_000L,
                Station = kind,
                StationAddress = (byte)station,
                TerminalId = id,
                Nrzi = nrzi,
                Units = units,
                DisplayModel = model,
                ListenAddress = listen,
                Port = port,
                CallHost = callHost,
                CallPort = callPort,
            };
            Add(address, settings);
        }
    }
}
