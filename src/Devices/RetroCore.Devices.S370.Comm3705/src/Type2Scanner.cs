//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Chips;
using RetroCore.CPU.IBM3705;
using RetroCore.Devices.S370.CommLines;

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>
    /// A type 2 attachment base with one type 2 communication scanner (GC30-3004-6 chapter 7;
    /// SY27-0107-6 volume 2 chapter B), type 1 line interface bases and line sets 1D with modem
    /// clocks (chapter C). This file is the scan: when an interface gets its bit service and how a
    /// level 2 request is made; the external registers and the bit work are in the other two.
    /// </summary>
    /// <remarks>
    /// <para>The scan counter steps all the time, 96 positions; an interface is served when its
    /// position comes. Only positions with something to do are run: one after a strobe of the line's
    /// clock, one for a set mode, one for a level 2 request that had to wait, and every one while a
    /// display request is on. A line on which nothing changes any more (idle marks, a wait for a
    /// signal) is not strobed until something can change: the strobes left out would change nothing.</para>
    /// <para>All times are nanoseconds of the controller's own line time.</para>
    /// </remarks>
    [Chip(0,
        Name = "IBM 3705 type 2 scanner",
        Description = "External registers X'40' to X'47' of the 3705: the lines and their control words",
        Manufacturer = "IBM")]
    [ChipIndirectRegisterMap(typeof(Type2ScannerRegister), RegisterWidthBytes = 2)]
    public sealed partial class Type2Scanner : IIndirectRegisterFile
    {
        private readonly Ibm3705Cpu _cpu;
        private readonly Ibm3705Controller _controller;
        private readonly InterfaceControlWord[] _words = new InterfaceControlWord[Interfaces];
        private readonly LineInterface[] _lines;
        private readonly LineClock[] _clocks;
        private readonly byte[] _scanOrder = new byte[Interfaces];
        private readonly int[] _priorityAddress = new int[4];
        private readonly bool[] _priorityOccupied = new bool[4];
        private readonly long _stepNanoseconds;
        private long _now;

        /// <summary>The interface addresses of a scanner: six line interface bases of 16.</summary>
        public const int Interfaces = 96;

        /// <summary>The first interface address of scanner 1 (LIB position 1 is 010 in the address, page B-280).</summary>
        public const int FirstAddress = 0x020;

        /// <summary>A scan distance of an interface the scan counter does not come to.</summary>
        private const byte NeverScanned = 0xFF;

        /// <summary>Make a scanner.</summary>
        /// <param name="controller">The controller.</param>
        /// <param name="cpu">Its processor.</param>
        /// <param name="model">The model, for the scan speed.</param>
        /// <param name="lines">The lines and the business machine clocks.</param>
        internal Type2Scanner(Ibm3705Controller controller, Ibm3705Cpu cpu, Ibm3705Model model, CommLineFile lines)
        {
            _controller = controller;
            _cpu = cpu;

            // Page B-220: C01 steps every 1.6, 2.0 or 1.8 microseconds.
            _stepNanoseconds = model == Ibm3705Model.Ibm3705I ? 1600 : model == Ibm3705Model.Ibm3705IIModelsJToL ? 1800 : 2000;
            _clocks = new LineClock[lines.Clocks.Length];
            for (int i = 0; i < _clocks.Length; i++) _clocks[i] = new LineClock(lines.Clocks[i]);
            _lines = new LineInterface[lines.Lines.Count];
            List<CommLine> installed = new List<CommLine>(_lines.Length);
            using (IEnumerator<KeyValuePair<int, CommLineSettings>> each = lines.Lines.GetEnumerator())
            {
                for (int i = 0; each.MoveNext(); i++)
                {
                    LineInterface line = new LineInterface(each.Current.Key - FirstAddress, new CommLine(each.Current.Value, each.Current.Value.CreateStation()));
                    _lines[i] = line;
                    line.Line.Woken += () => Touch(line);
                    installed.Add(line.Line);
                }
            }

            Lines = installed;
            BuildScanOrder();
        }

        /// <summary>Gets the lines, in the order of their interface addresses.</summary>
        public IReadOnlyList<CommLine> Lines { get; }

        /// <summary>Gets the level 2 request for Input X'77'.</summary>
        internal ushort Requests77 => AnyOccupied ? Ibm3705Requests.ScannerL2 : (ushort)0;

        /// <summary>Gets when the scanner next has something to do, in line time; <see cref="long.MaxValue"/> for never.</summary>
        public long NextEvent { get; private set; } = long.MaxValue;

        private bool AnyOccupied => _priorityOccupied[0] || _priorityOccupied[1] || _priorityOccupied[2] || _priorityOccupied[3];

        /// <summary>The interface address of a line.</summary>
        /// <param name="number">The line's number in <see cref="Lines"/>.</param>
        /// <returns>The address.</returns>
        public int AddressOf(int number) => _lines[number].Index + FirstAddress;

        /// <summary>A line's state in plain words: the control fields and the modem signals.</summary>
        /// <param name="number">The line's number in <see cref="Lines"/>.</param>
        /// <returns>The text.</returns>
        public string Describe(int number)
        {
            LineInterface line = _lines[number];
            ref InterfaceControlWord word = ref _words[line.Index];
            CommLine modem = line.Line;
            return string.Format(CultureInfo.InvariantCulture, "{0:X3} {1} bps {2} LCD {3:X} PCF {4:X} SCF {5:X2}{6}{7}{8}{9}{10}{11}",
                line.Index + FirstAddress, modem.Settings.BitsPerSecond, modem.Settings.Station, word.Lcd, word.Pcf, word.Scf,
                modem.DataTerminalReady ? " DTR" : string.Empty, modem.DataSetReady ? " DSR" : string.Empty, modem.RequestToSend ? " RTS" : string.Empty,
                modem.ClearToSend(_now) ? " CTS" : string.Empty, modem.CarrierDetect ? " RLSD" : string.Empty, modem.RingIndicator ? " RI" : string.Empty);
        }

        /// <summary>Run everything due up to a time, in the order of the times.</summary>
        /// <param name="until">Line time.</param>
        internal void Advance(long until)
        {
            while (NextEvent <= until)
            {
                LineInterface line = _lines[0];
                long due = Math.Min(line.Strobe, line.Scan);
                for (int i = 1; i < _lines.Length; i++)
                {
                    long other = Math.Min(_lines[i].Strobe, _lines[i].Scan);
                    if (other >= due) continue;
                    due = other;
                    line = _lines[i];
                }

                _now = due;
                if (line.Strobe == due) Strobe(line);
                else ScanInterface(line);
                FindNextEvent();
            }

            _now = until;
        }

        /// <summary>The clock of a line strobes its interface: the bits are exchanged and bit service is asked for (page C-210).</summary>
        private void Strobe(LineInterface line)
        {
            if (line.ExternalClock) line.ReceiveBuffer = line.Line.Bit(line.TransmitMode, line.SendData, _now);
            else line.Line.Advance(_now);

            // A trigger still on is an overrun, which the type 2 scanner does not look at (page B-270:
            // "bit overrun reset" is grounded in it); the bit is lost.
            line.BitService = true;
            line.Strobe = NextStrobe(line, _now);
            ScheduleScan(line);
        }

        /// <summary>The scan counter is at an interface.</summary>
        private void ScanInterface(LineInterface line)
        {
            line.Scan = long.MaxValue;
            ref InterfaceControlWord word = ref _words[line.Index];
            if (line.SetMode) LoadModeRegister(line, ref word);
            if (word.Display) LatchDisplay(line, in word);
            bool steady = false;
            if (line.BitService)
            {
                line.BitService = false;
                InterfaceControlWord before = word;
                BitService(line, ref word);
                steady = word.SameAs(in before);
            }

            if (word.Pending && !_priorityOccupied[word.Priority])
            {
                word.Pending = false;
                Occupy(line.Index, word.Priority);
            }

            if (line.Line.SetControls(line.DataTerminalReady, line.RequestToSend, _now)) steady = false;
            if (word.Display) ScheduleScan(line);
            if (!steady || (word.Transmits && word.Pcf != 0x8)) return;
            long change = line.Line.NextChange(_now);
            if (change <= _now) return;
            line.Strobe = change == long.MaxValue ? long.MaxValue : NextStrobe(line, change - 1);
        }

        /// <summary>A set mode loads the A register at the next scan; bit service is not needed (page B-270).</summary>
        private void LoadModeRegister(LineInterface line, ref InterfaceControlWord word)
        {
            line.SetMode = false;
            if (word.Pcf != 0x1) return;

            // SDF 3 to 9: diagnostic mode, data terminal ready, synchronous, external clock, data rate, oscillator.
            if ((word.Sdf & 0x040) != 0)
            {
                _cpu.NotBuilt("the diagnostic and modem wrap of the type 2 scanner (set mode with SDF bit 3 on)");
                return;
            }

            line.DataTerminalReady = (word.Sdf & 0x020) != 0;
            line.ExternalClock = (word.Sdf & 0x008) != 0;
            line.Oscillator = word.Sdf & 3;
            line.Strobe = NextStrobe(line, _now);
        }

        /// <summary>Ask for level 2 for an interface (pages B-300 and B-310).</summary>
        /// <param name="line">The interface.</param>
        /// <param name="word">Its control word.</param>
        /// <param name="service">The service request interlock is wanted; a flag and an abort do not set it.</param>
        private void InterruptGo(LineInterface line, ref InterfaceControlWord word, bool service)
        {
            const int Checks = InterfaceControlWord.Abort | InterfaceControlWord.Overrun | InterfaceControlWord.ModemCheck;
            if (service && (word.Scf & Checks) == 0) word.Scf |= InterfaceControlWord.Service;
            if (_priorityOccupied[word.Priority]) word.Pending = true;
            else Occupy(line.Index, word.Priority);
        }

        private void Occupy(int index, int priority)
        {
            _priorityOccupied[priority] = true;
            _priorityAddress[priority] = index + FirstAddress;
            _controller.ShowRequests();
        }

        /// <summary>The program or the far end changed something: the line's clock counts again.</summary>
        private void Touch(LineInterface line)
        {
            if (IsDisabled(line)) return;
            long strobe = NextStrobe(line, _now);
            if (strobe < line.Strobe) line.Strobe = strobe;
            FindNextEvent();
        }

        private void ScheduleScan(LineInterface line)
        {
            if (IsDisabled(line)) return;
            long step = (_now / _stepNanoseconds) + 1;
            long scan = (step + line.ScanDistance[step % Interfaces]) * _stepNanoseconds;
            if (line.ScanDistance[step % Interfaces] != NeverScanned && scan < line.Scan) line.Scan = scan;
        }

        private long NextStrobe(LineInterface line, long time)
        {
            if (IsDisabled(line)) return long.MaxValue;
            if (line.ExternalClock) return line.Line.NextBit(time);

            // A business machine clock that is not installed gives no bit service.
            return line.Oscillator < _clocks.Length ? _clocks[line.Oscillator].NextAfter(time) : long.MaxValue;
        }

        private bool IsDisabled(LineInterface line) => _disabled || (_disabledBases & (1 << line.Base)) != 0;

        private void FindNextEvent()
        {
            long next = long.MaxValue;
            for (int i = 0; i < _lines.Length; i++) next = Math.Min(next, Math.Min(_lines[i].Strobe, _lines[i].Scan));
            NextEvent = next;
        }

        /// <summary>
        /// The interface scanned at each scan counter value: a base's even addresses, then its odd
        /// ones (page B-240), changed by the address substitution (page B-220) and the upper scan
        /// limit (page B-230).
        /// </summary>
        private void BuildScanOrder()
        {
            for (int i = 0; i < Interfaces; i++)
            {
                int lib = i >> 4;
                int address = (i & 8) == 0 ? (i & 7) << 1 : ((i & 7) << 1) | 1;
                int substitution = address >= 8 ? 0x8 >> (7 - (address >> 1)) : 0;
                if ((_substitution & substitution) != 0)
                {
                    // E and F give 0, C and D give 2, A and B give 4, 8 and 9 give 6.
                    lib = 0;
                    address = (7 - (address >> 1)) << 1;
                }

                switch (_scanLimit)
                {
                    case 2:
                        lib %= 3;
                        break;
                    case 3:
                        lib = 0;
                        break;
                    case 1:
                        lib = 0;
                        address = (address & 0x6) | (address >> 3);
                        break;
                }

                _scanOrder[i] = (byte)((lib << 4) | address);
            }

            for (int i = 0; i < _lines.Length; i++)
            {
                byte[] distance = _lines[i].ScanDistance;
                byte until = NeverScanned;
                for (int n = (2 * Interfaces) - 1; n >= 0; n--)
                {
                    if (_scanOrder[n % Interfaces] == _lines[i].Index) until = 0;
                    else if (until != NeverScanned) until++;
                    if (n < Interfaces) distance[n] = until;
                }
            }
        }
    }
}
