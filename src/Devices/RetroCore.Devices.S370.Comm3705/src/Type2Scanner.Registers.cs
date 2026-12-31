//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>The external registers X'40' to X'47' (GC30-3004-6 pages 7-18 to 7-20 and B-6 to B-10; SY27-0107-6 pages B-120 to B-210).</summary>
    public sealed partial class Type2Scanner
    {
        private InterfaceControlWord _input;
        private int _abar;
        private int _selectedPriority = -1;
        private int _substitution;
        private int _scanLimit;
        private bool _disabled = true;
        private int _disabledBases;
        private ushort _displayRegister;

        /// <summary>Input from a register.</summary>
        /// <param name="register">The register.</param>
        /// <param name="value">The value.</param>
        /// <returns>False when nothing answers.</returns>
        internal bool TryInput(int register, out ushort value)
        {
            Advance(_controller.LineTime);
            value = 0;
            if (register == 0x40)
            {
                value = RegisterValue(register);
                if (_cpu.Registers.State.Level == 2) FreeSelectedPriority();
                return true;
            }

            if (register is < 0x43 or > 0x47 || !ScannerSelected) return false;
            value = RegisterValue(register);
            return true;
        }

        /// <summary>
        /// Gives a register as the program would read it, and the two it can only write as they were written, whether or not the scanner would answer the program now. Nothing
        /// is taken and nothing moves on.
        /// </summary>
        /// <param name="channel">
        /// Not used, there is one set.
        /// </param>
        /// <param name="registerIndex">
        /// The number of the external register.
        /// </param>
        /// <returns>
        /// The register, or 0 for a number that is not one.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex) => registerIndex switch
        {
            0x41 => (ushort)(_substitution << 2),
            0x42 => (ushort)_scanLimit,
            _ => RegisterValue(registerIndex),
        };

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <summary>What an Input gives. Changes nothing.</summary>
        private ushort RegisterValue(int register) => register switch
        {
            0x40 => (ushort)(0x0800 | (_abar << 1)),
            0x44 => _input.Input44,
            0x45 => _input.Input45,
            0x46 => _displayRegister,
            0x47 => _input.Input47,

            // X'43', the check register: none of the circuits it checks can fail here.
            _ => 0,
        };

        /// <summary>Output to a register.</summary>
        /// <param name="register">The register.</param>
        /// <param name="value">The value.</param>
        /// <returns>False when nothing answers.</returns>
        internal bool TryOutput(int register, ushort value)
        {
            if (register is < 0x40 or > 0x47) return false;
            Advance(_controller.LineTime);
            if (register == 0x40)
            {
                _abar = (value >> 1) & 0x1FF;

                // Only levels 3 and 4 also load the input register (GC30-3004-6 figure 7-6).
                if (_cpu.Registers.State.Level is 3 or 4 && ScannerSelected) _input = _words[WordIndex()];
                return true;
            }

            if (register == 0x41)
            {
                _substitution = (value >> 2) & 0xF;
                RebuildScanOrder();
                return true;
            }

            if (!ScannerSelected) return false;
            if (register == 0x42)
            {
                _scanLimit = value & 3;
                RebuildScanOrder();
                return true;
            }

            if (register == 0x43)
            {
                Control(value);
                return true;
            }

            SetWord(register, value);
            return true;
        }

        /// <summary>Program level 2 is entered: the address register and the input register get the interface of the highest priority.</summary>
        internal void EnterLevelTwo()
        {
            for (_selectedPriority = 3; _selectedPriority >= 0 && !_priorityOccupied[_selectedPriority]; _selectedPriority--)
            {
            }

            // A diagnostic level 2 request leaves them as they are.
            if (_selectedPriority < 0) return;
            _abar = _priorityAddress[_selectedPriority];
            _input = _words[WordIndex()];
        }

        /// <summary>Power on and IPL phase 1.</summary>
        internal void GeneralReset()
        {
            _now = _controller.LineTime;
            for (int i = 0; i < _priorityOccupied.Length; i++) _priorityOccupied[i] = false;
            _selectedPriority = -1;
            _substitution = 0;
            _disabledBases = 0;
            Disable();
            _controller.ShowRequests();
        }

        /// <summary>Whether the address register selects this scanner, the first.</summary>
        private bool ScannerSelected => _abar >> 7 == 0;

        /// <summary>The control word the address register selects.</summary>
        private int WordIndex()
        {
            int index = (_abar & 0x7F) - FirstAddress;

            // LIB 000 and 001 are not positions (page B-280); the manuals do not say what they select.
            if (index < 0) _cpu.NotBuilt("interface address " + _abar.ToString("X3", CultureInfo.InvariantCulture) + " of the type 2 scanner");
            return index;
        }

        /// <summary>The line at a control word, or null.</summary>
        private LineInterface? LineAt(int index)
        {
            for (int i = 0; i < _lines.Length; i++)
            {
                if (_lines[i].Index == index) return _lines[i];
            }

            return null;
        }

        /// <summary>Input X'40' in level 2: the priority register is available again.</summary>
        private void FreeSelectedPriority()
        {
            if (_selectedPriority < 0) return;
            _priorityOccupied[_selectedPriority] = false;
            _selectedPriority = -1;
            for (int i = 0; i < _lines.Length; i++)
            {
                if (_words[_lines[i].Index].Pending) ScheduleScan(_lines[i]);
            }

            FindNextEvent();
            _controller.ShowRequests();
        }

        /// <summary>Output X'43' (pages B-160 and B-170): bit 0.0 sets what the other bits name, 0.1 resets it.</summary>
        private void Control(ushort value)
        {
            bool set = (value & 0x8000) != 0;
            if (set == ((value & 0x4000) != 0)) return;
            if ((value & 0x2000) != 0)
            {
                int index = WordIndex();
                _words[index].Display = set;
                if (set)
                {
                    LineInterface line = LineForScan(index);
                    ScheduleScan(line);
                }
            }

            int bases = ((value >> 8) & 1) | ((value >> 6) & 2) | ((value >> 4) & 4) | ((value >> 2) & 8) | (value & 0x10) | ((value << 2) & 0x20);
            int before = _disabledBases;
            _disabledBases = set ? before | bases : before & ~bases;
            if (set)
            {
                // A disabled base resets its lines' states and pending requests, at their scans; here at once.
                for (int i = 0; i < Interfaces; i++)
                {
                    if ((bases & (1 << (i >> 4))) == 0) continue;
                    _words[i].Pcf = 0;
                    _words[i].Pending = false;
                }
            }

            bool enabled = false;
            if ((value & 0x0002) != 0)
            {
                if (set) Disable();
                else
                {
                    enabled = _disabled;
                    _disabled = false;
                }
            }

            for (int i = 0; i < _lines.Length; i++)
            {
                LineInterface line = _lines[i];
                if (IsDisabled(line))
                {
                    line.Strobe = long.MaxValue;
                    line.Scan = long.MaxValue;
                }
                else if (enabled || (before & ~_disabledBases & (1 << line.Base)) != 0)
                {
                    line.Strobe = NextStrobe(line, _now);
                    if (_words[line.Index].Display) ScheduleScan(line);
                }
            }

            FindNextEvent();
        }

        /// <summary>The scanner's disable latch on: what a reset does (GC30-3004-6 page 7-16).</summary>
        private void Disable()
        {
            _disabled = true;
            _scanLimit = 0;
            for (int i = 0; i < Interfaces; i++)
            {
                ref InterfaceControlWord word = ref _words[i];
                word.Pcf = 0;
                word.Ones = 0;
                word.LastState = false;
                word.Display = false;
                word.Pending = false;
            }

            for (int i = 0; i < _lines.Length; i++)
            {
                LineInterface line = _lines[i];
                line.Reset();
                line.BitService = false;
                line.SetMode = false;
                line.Strobe = long.MaxValue;
                line.Scan = long.MaxValue;
                line.Line.SetControls(false, false, _now);
            }

            RebuildScanOrder();
        }

        /// <summary>Outputs X'44' to X'47' (pages B-180 to B-210).</summary>
        private void SetWord(int register, ushort value)
        {
            int index = WordIndex();
            ref InterfaceControlWord word = ref _words[index];
            switch (register)
            {
                case 0x44:
                    word.Scf &= ~((value >> 8) & (InterfaceControlWord.Abort | InterfaceControlWord.Service | InterfaceControlWord.Overrun
                        | InterfaceControlWord.ModemCheck | InterfaceControlWord.Flag));
                    word.Scf = (word.Scf & ~(InterfaceControlWord.ProgramFlag | InterfaceControlWord.PadFlag))
                        | ((value >> 8) & (InterfaceControlWord.ProgramFlag | InterfaceControlWord.PadFlag));
                    word.Pdf = value & 0xFF;
                    break;
                case 0x45:
                    word.Lcd = (value >> 4) & 0xF;
                    word.Pcf = value & 0xF;
                    break;
                case 0x46:
                    word.Nrzi = (value & 0x8000) != 0;
                    word.Sdf = value & 0x3FF;
                    break;
                default:
                    word.Ones = (value >> 7) & 7;
                    word.LastState = (value & 0x0040) != 0;
                    word.Reserved = (value >> 3) & 3;
                    if ((value & 0x0004) != 0) word.Pending = true;
                    word.Priority = value & 3;
                    break;
            }

            LineInterface? line = word.Pending ? LineForScan(index) : LineAt(index);
            if (line == null) return;
            if (register == 0x45)
            {
                line.SetMode = word.Pcf == 0x1;
                line.TurnaroundTaken = false;
            }

            if (line.SetMode || word.Pending) ScheduleScan(line);
            Touch(line);
            FindNextEvent();
        }

        /// <summary>The line at a control word that must be scanned without bit service.</summary>
        private LineInterface LineForScan(int index)
        {
            LineInterface? line = LineAt(index);
            if (line != null) return line;
            _cpu.NotBuilt("a display or level 2 request of interface " + (index + FirstAddress).ToString("X3", CultureInfo.InvariantCulture) + ", which has no line");
            return _lines[0];
        }

        private void LatchDisplay(LineInterface line, in InterfaceControlWord word)
        {
            int value = 0;
            if (line.Line.ClearToSend(_now)) value |= 0x8000;
            if (line.Line.RingIndicator) value |= 0x4000;
            if (line.Line.DataSetReady) value |= 0x2000;
            if (line.Line.CarrierDetect) value |= 0x1000;
            if (line.ReceiveBuffer) value |= 0x0800;
            if (line.BitService) value |= 0x0200;
            _displayRegister = (ushort)value;
        }

        /// <summary>The scan addressing changed: waiting scans come at other times.</summary>
        private void RebuildScanOrder()
        {
            BuildScanOrder();
            for (int i = 0; i < _lines.Length; i++)
            {
                LineInterface line = _lines[i];
                line.Scan = long.MaxValue;
                if (line.BitService || line.SetMode || _words[line.Index].Display || _words[line.Index].Pending) ScheduleScan(line);
            }

            FindNextEvent();
        }
    }
}
