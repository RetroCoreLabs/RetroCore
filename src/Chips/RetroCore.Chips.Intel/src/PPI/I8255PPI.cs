//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Intel.PPI
{
    /// <summary>
    /// Intel 8255 / 8255A Programmable Peripheral Interface — 24 I/O pins as three
    /// 8-bit ports (A, B, C) plus a control word.
    /// </summary>
    /// <remarks>
    /// Supports Mode 0 (basic latched/buffered I/O), Mode 1 (strobed I/O with
    /// IBF/OBF/INTR handshaking), Mode 2 (bidirectional port A), and the Port C
    /// bit set/reset command. On the IBM PC/XT the system PPI sits at ports
    /// 0x60-0x63: port A reads keyboard scan codes, port B drives system control
    /// (speaker gate, keyboard control, DIP-switch bank select) and port C reads the
    /// configuration DIP switches.
    ///
    /// <para>The chip is asynchronous — all behaviour is driven by port reads/writes
    /// and by the machine pushing external pin state via <see cref="SetPortAInput"/>,
    /// <see cref="SetPortBInput"/> and <see cref="SetPortCInput"/>. Output-latch
    /// changes are surfaced through the <see cref="OnPortAChanged"/> /
    /// <see cref="OnPortBChanged"/> / <see cref="OnPortCChanged"/> events.</para>
    /// </remarks>
    [Chip(0,
        Name = "Intel 8255A PPI",
        Description = "Programmable Peripheral Interface — 24 I/O pins as three 8-bit ports with handshaking",
        Manufacturer = "Intel",
        PartNumber = "8255A",
        Year = 1976)]
    [ChipRegisterMap(typeof(I8255Register))]
    [ChipIndirectRegisterMap(typeof(I8255InternalRegister), RegionName = "Internal registers")]
    public class I8255PPI : ChipBase, IIODevice, IIndirectRegisterFile
    {
        private readonly uint _startPort;
        private readonly uint _endPort;

        private byte _portA;
        private byte _portB;
        private byte _portC;
        private byte _portAInput;
        private byte _portBInput;
        private byte _portCInput;

        private byte _controlWord = 0x9B; // reset: all inputs, Mode 0
        private byte _groupAMode;
        private byte _groupBMode;
        private bool _portAInputMode = true;
        private bool _portBInputMode = true;
        private bool _portCUpperInput = true;
        private bool _portCLowerInput = true;

        private bool _ibfA, _obfA, _intrA, _inteA;
        private bool _ibfB, _obfB, _intrB, _inteB;
        private bool _mode2Direction = true;

        /// <summary>Raised when port A's output latch changes.</summary>
        public event PpiPortChangedHandler? OnPortAChanged;

        /// <summary>Raised when port B's output latch changes (the IBM PC routes Port-61h system control through here).</summary>
        public event PpiPortChangedHandler? OnPortBChanged;

        /// <summary>Raised when port C's output latch changes.</summary>
        public event PpiPortChangedHandler? OnPortCChanged;

        /// <summary>Raised when a handshaking-mode interrupt is requested.</summary>
        public event PpiInterruptHandler? OnInterruptRequest;

        /// <summary>
        /// Construct an 8255 PPI.
        /// </summary>
        /// <param name="startPort">Base I/O port (0x60 on the IBM PC).</param>
        /// <param name="length">Number of ports claimed (4 — A, B, C, control).</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public I8255PPI(uint startPort, uint length, string name)
        {
            _startPort = startPort;
            _endPort = startPort + length - 1;
            Name = name;
            Reset();
        }

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        /// <remarks>In Mode 1/2 a port A/B read clears that port's Input-Buffer-Full flag; port C and the control word read without side effects.</remarks>
        public byte ReadPort(uint port)
        {
            I8255Register r = (I8255Register)(port - _startPort);
            return r switch
            {
                I8255Register.PortA => ReadPortA(false),
                I8255Register.PortB => ReadPortB(false),
                I8255Register.PortC => ReadPortC(),
                I8255Register.ControlWord => _controlWord,
                _ => 0xFF,
            };
        }

        /// <inheritdoc/>
        /// <remarks>Side-effect-free read for debug tooling — returns the same bytes as <see cref="ReadPort"/> without clearing the IBF handshake flags.</remarks>
        public override byte PeekPort(uint port)
        {
            I8255Register r = (I8255Register)(port - _startPort);
            return r switch
            {
                I8255Register.PortA => ReadPortA(true),
                I8255Register.PortB => ReadPortB(true),
                I8255Register.PortC => ReadPortC(),
                I8255Register.ControlWord => _controlWord,
                _ => 0xFF,
            };
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            switch ((I8255InternalRegister)registerIndex)
            {
                case I8255InternalRegister.PortAOutput: return _portA;
                case I8255InternalRegister.PortBOutput: return _portB;
                case I8255InternalRegister.PortCOutput: return _portC;
                case I8255InternalRegister.PortAInput: return _portAInput;
                case I8255InternalRegister.PortBInput: return _portBInput;
                case I8255InternalRegister.PortCInput: return _portCInput;
                case I8255InternalRegister.GroupAFlags: return PackFlags(_ibfA, _obfA, _intrA, _inteA);
                case I8255InternalRegister.GroupBFlags: return PackFlags(_ibfB, _obfB, _intrB, _inteB);
                default: return 0;
            }
        }

        private static byte PackFlags(bool inputFull, bool outputFull, bool request, bool enable)
        {
            PpiGroupFlags flags = 0;
            if (inputFull) flags |= PpiGroupFlags.InputBufferFull;
            if (outputFull) flags |= PpiGroupFlags.OutputBufferFull;
            if (request) flags |= PpiGroupFlags.InterruptRequest;
            if (enable) flags |= PpiGroupFlags.InterruptEnable;
            return (byte)flags;
        }

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            I8255Register r = (I8255Register)(port - _startPort);
            switch (r)
            {
                case I8255Register.PortA:
                    WritePortA(value);
                    break;
                case I8255Register.PortB:
                    WritePortB(value);
                    break;
                case I8255Register.PortC:
                    WritePortC(value);
                    break;
                case I8255Register.ControlWord:
                    WriteControlWord(value);
                    break;
            }
        }

        /// <summary>
        /// Push an external value onto port A's input pins (e.g. a keyboard scan code).
        /// In Mode 1/2 input this also sets IBF and may raise an interrupt.
        /// </summary>
        /// <param name="value">The byte presented on the port A input pins.</param>
        public void SetPortAInput(byte value)
        {
            _portAInput = value;
            if (_groupAMode == 1 && _portAInputMode)
            {
                _ibfA = true;
                UpdateInterruptA();
            }
            else if (_groupAMode == 2)
            {
                _ibfA = true;
                _mode2Direction = true;
                UpdateInterruptA();
            }
        }

        /// <summary>
        /// Push an external value onto port B's input pins. In Mode 1 input this also
        /// sets IBF and may raise an interrupt.
        /// </summary>
        /// <param name="value">The byte presented on the port B input pins.</param>
        public void SetPortBInput(byte value)
        {
            _portBInput = value;
            if (_groupBMode == 1 && _portBInputMode)
            {
                _ibfB = true;
                UpdateInterruptB();
            }
        }

        /// <summary>
        /// Push an external value onto port C's input pins (e.g. the configuration DIP switches).
        /// </summary>
        /// <param name="value">The byte presented on the port C input pins.</param>
        public void SetPortCInput(byte value)
        {
            _portCInput = value;
        }

        /// <summary>Simulate an external ACK on port A, clearing OBF (Mode 1 output / Mode 2).</summary>
        public void AcknowledgePortA()
        {
            if ((_groupAMode == 1 && !_portAInputMode) || _groupAMode == 2)
            {
                _obfA = false;
                UpdateInterruptA();
            }
        }

        /// <summary>Simulate an external ACK on port B, clearing OBF (Mode 1 output).</summary>
        public void AcknowledgePortB()
        {
            if (_groupBMode == 1 && !_portBInputMode)
            {
                _obfB = false;
                UpdateInterruptB();
            }
        }

        /// <summary>Format the live state for debugging (control word, port latches, modes, handshake flags).</summary>
        /// <returns>A single-line summary of the PPI's current state.</returns>
        public string GetDebugState()
        {
            return $"CW=0x{_controlWord:X2} PA=0x{_portA:X2} PB=0x{_portB:X2} PC=0x{_portC:X2} " +
                   $"GroupA=Mode{_groupAMode} GroupB=Mode{_groupBMode} " +
                   $"IBFA={_ibfA} OBFA={_obfA} INTRA={_intrA} IBFB={_ibfB} OBFB={_obfB} INTRB={_intrB}";
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _controlWord = 0x9B;
            _portA = _portB = _portC = 0x00;
            _portAInput = _portBInput = _portCInput = 0x00;

            _groupAMode = 0;
            _groupBMode = 0;
            _portAInputMode = true;
            _portBInputMode = true;
            _portCUpperInput = true;
            _portCLowerInput = true;

            _ibfA = _obfA = _intrA = _inteA = false;
            _ibfB = _obfB = _intrB = _inteB = false;
            _mode2Direction = true;
        }

        // ── Private — port A ─────────────────────────────────────────────────────

        private byte ReadPortA(bool peek)
        {
            if (_groupAMode == 2)
            {
                byte value = _portAInput;
                if (!peek && _mode2Direction)
                {
                    _ibfA = false;
                    UpdateInterruptA();
                }
                return value;
            }
            if (_groupAMode == 1)
            {
                if (_portAInputMode)
                {
                    byte value = _portAInput;
                    if (!peek)
                    {
                        _ibfA = false;
                        UpdateInterruptA();
                    }
                    return value;
                }
                return _portA;
            }
            return _portAInputMode ? _portAInput : _portA;
        }

        private void WritePortA(byte value)
        {
            if (_groupAMode == 2)
            {
                _portA = value;
                _obfA = true;
                _mode2Direction = false;
                UpdateInterruptA();
                OnPortAChanged?.Invoke(value);
            }
            else if (_groupAMode == 1 && !_portAInputMode)
            {
                _portA = value;
                _obfA = true;
                UpdateInterruptA();
                OnPortAChanged?.Invoke(value);
            }
            else if (_groupAMode == 0 && !_portAInputMode)
            {
                _portA = value;
                OnPortAChanged?.Invoke(value);
            }
        }

        // ── Private — port B ─────────────────────────────────────────────────────

        private byte ReadPortB(bool peek)
        {
            if (_groupBMode == 1)
            {
                if (_portBInputMode)
                {
                    byte value = _portBInput;
                    if (!peek)
                    {
                        _ibfB = false;
                        UpdateInterruptB();
                    }
                    return value;
                }
                return _portB;
            }
            return _portBInputMode ? _portBInput : _portB;
        }

        private void WritePortB(byte value)
        {
            if (_groupBMode == 1 && !_portBInputMode)
            {
                _portB = value;
                _obfB = true;
                UpdateInterruptB();
                OnPortBChanged?.Invoke(value);
            }
            else if (_groupBMode == 0 && !_portBInputMode)
            {
                _portB = value;
                OnPortBChanged?.Invoke(value);
            }
        }

        // ── Private — port C ─────────────────────────────────────────────────────

        private byte ReadPortC()
        {
            byte value = 0x00;

            // Upper nibble (PC7-PC4).
            if (_groupAMode == 0)
            {
                value |= _portCUpperInput ? (byte)(_portCInput & 0xF0) : (byte)(_portC & 0xF0);
            }
            else if (_groupAMode == 1)
            {
                if (_portAInputMode)
                {
                    // Port A input: PC5 = IBFA, PC3 = INTRA; PC7/PC6 are I/O.
                    value |= (byte)((_ibfA ? 0x20 : 0x00) | (_intrA ? 0x08 : 0x00));
                    value |= (byte)(_portC & 0xC0);
                }
                else
                {
                    // Port A output: PC7 = /OBFA, PC3 = INTRA; PC5/PC4 are I/O.
                    value |= (byte)((_obfA ? 0x00 : 0x80) | (_intrA ? 0x08 : 0x00));
                    value |= (byte)(_portC & 0x30);
                }
            }
            else if (_groupAMode == 2)
            {
                value |= (byte)((_obfA ? 0x00 : 0x80) | (_ibfA ? 0x20 : 0x00) | (_intrA ? 0x08 : 0x00));
                value |= (byte)(_portC & 0x50);
            }

            // Lower nibble (PC3-PC0).
            if (_groupBMode == 0)
            {
                value |= _portCLowerInput ? (byte)(_portCInput & 0x0F) : (byte)(_portC & 0x0F);
            }
            else if (_groupBMode == 1)
            {
                if (_portBInputMode)
                {
                    value |= (byte)((_ibfB ? 0x04 : 0x00) | (_intrB ? 0x01 : 0x00));
                    if (_groupAMode == 0 && _portCUpperInput)
                        value |= (byte)(_portCInput & 0x08);
                }
                else
                {
                    value |= (byte)((_obfB ? 0x00 : 0x02) | (_intrB ? 0x01 : 0x00));
                    if (_groupAMode == 0)
                        value |= (byte)(_portC & 0x08);
                }
            }

            return value;
        }

        private void WritePortC(byte value)
        {
            if (_groupAMode == 0 && !_portCUpperInput)
            {
                _portC = (byte)((_portC & 0x0F) | (value & 0xF0));
                OnPortCChanged?.Invoke(_portC);
            }
            else if (_groupAMode != 0)
            {
                _portC = (byte)((_portC & 0xF0) | (value & 0x0F));
            }

            if (_groupBMode == 0 && !_portCLowerInput)
            {
                _portC = (byte)((_portC & 0xF0) | (value & 0x0F));
                OnPortCChanged?.Invoke(_portC);
            }
        }

        // ── Private — control word ───────────────────────────────────────────────

        private void WriteControlWord(byte value)
        {
            if ((value & 0x80) != 0)
                WriteModeDefinition(value);
            else
                WriteBSR(value);
        }

        private void WriteModeDefinition(byte value)
        {
            _controlWord = value;

            byte groupAModeBits = (byte)((value >> 5) & 0x03);
            _groupAMode = groupAModeBits == 0x00 ? (byte)0 : groupAModeBits == 0x01 ? (byte)1 : (byte)2;
            _portAInputMode = (value & 0x10) != 0;
            _portCUpperInput = (value & 0x08) != 0;

            _groupBMode = (byte)((value & 0x04) != 0 ? 1 : 0);
            _portBInputMode = (value & 0x02) != 0;
            _portCLowerInput = (value & 0x01) != 0;

            _ibfA = _obfA = _intrA = false;
            _ibfB = _obfB = _intrB = false;
        }

        private void WriteBSR(byte value)
        {
            byte bitSelect = (byte)((value >> 1) & 0x07);
            bool bitValue = (value & 0x01) != 0;
            byte mask = (byte)(1 << bitSelect);

            if (bitValue)
                _portC |= mask;
            else
                _portC &= (byte)~mask;

            UpdateINTEFlags();
            OnPortCChanged?.Invoke(_portC);
        }

        // ── Private — handshaking / interrupts ───────────────────────────────────

        private void UpdateINTEFlags()
        {
            if (_groupAMode == 1)
                _inteA = _portAInputMode ? (_portC & 0x10) != 0 : (_portC & 0x40) != 0;
            else if (_groupAMode == 2)
                _inteA = (_portC & 0x40) != 0;

            if (_groupBMode == 1)
                _inteB = (_portC & 0x04) != 0;
        }

        private void UpdateInterruptA()
        {
            bool oldIntr = _intrA;
            if (_groupAMode == 1)
                _intrA = _portAInputMode ? (_ibfA && _inteA) : (!_obfA && _inteA);
            else if (_groupAMode == 2)
                _intrA = (_ibfA && _inteA) || (!_obfA && _inteA);

            if (_intrA && !oldIntr)
                OnInterruptRequest?.Invoke(true);
        }

        private void UpdateInterruptB()
        {
            bool oldIntr = _intrB;
            if (_groupBMode == 1)
                _intrB = _portBInputMode ? (_ibfB && _inteB) : (!_obfB && _inteB);

            if (_intrB && !oldIntr)
                OnInterruptRequest?.Invoke(false);
        }
    }
}
