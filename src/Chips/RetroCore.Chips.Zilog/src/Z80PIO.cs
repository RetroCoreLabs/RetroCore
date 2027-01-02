//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/z80pio.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//
// Z80 PIO (Z8420) behaviour ported from MAME z80pio_device (z80pio.cpp / z80pio.h).
// MAME note preserved: if port A is bidirectional, port B should not issue interrupts
// in bit mode — not modelled here (not modelled in MAME either).
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Zilog
{
    /// <summary>How the two low address bits decode into port / register on the PIO.</summary>
    public enum PioRegisterMap
    {
        /// <summary>MAME default — low bit picks port A vs B, next bit picks data vs control register.</summary>
        Standard,
        /// <summary>Alternate layout — low bit picks data vs control, next bit picks port A vs B.</summary>
        Alternate
    }

    /// <summary>
    /// Zilog Z80 PIO (Z8420) — two-port parallel I/O controller. Each port
    /// can run in output, input, bidirectional (port A only), or bit-control
    /// mode with per-bit interrupts and programmable masks.
    ///
    /// <para><b>Used by:</b> Tiki-100, Amstrad CPC, MSX, ZX Spectrum 128,
    /// Spectrum+3, Sharp MZ, countless CP/M boards.</para>
    ///
    /// <para>Interrupt requests surface via the <see cref="OnInterrupt"/>
    /// named-delegate event. The machine wires that to its CPU's IM 2 path
    /// (typically <c>cpu.SetINT(vectorByte)</c> when level is non-zero) so
    /// this chip stays CPU-agnostic.</para>
    /// </summary>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    // The Z80 PIO has two register maps, one for each layout. Its
    // four bus offsets decode to {port A/B} × {data/control}, but WHICH offset
    // maps to which register depends on the runtime PioRegisterMap mode
    // (Standard: low bit = port, next = data/control; Alternate: swapped — see
    // Read/Write below). One static offset→register enum would be correct for
    // only one of the two layouts, so HasRegisterRegion picks the one at hand.
    // The settings of a port are write-only on the bus and are shown through
    // the indirect map (cf. Z8530, AY-3-8910).
    [Chip(4_000_000,
        Name = "Z80 PIO",
        Description = "Parallel I/O Controller — two 8-bit ports with mode/bit-control and Mode-2 interrupts",
        Manufacturer = "Zilog",
        PartNumber = "Z8420",
        Year = 1976)]
    [ChipRegisterMap(typeof(Z80PioStandardPort), RegionName = StandardRegion)]
    [ChipRegisterMap(typeof(Z80PioAlternatePort), RegionName = AlternateRegion)]
    // The two halves of the chip are ports, and they carry the letters of the data sheet. Zilog Z80 Family CPU
    // Peripherals User Manual (UM008101-0601), chapter "Parallel Input/Output", pin description: "B/A Sel. Port B or
    // A Select (input, active High). This pin defines which port is accessed during a data transfer between the Z80
    // CPU and the Z80 PIO. A Low level on this pin selects Port A while a High level selects Port B."
    // PeekIndirectRegister takes 0 (PortA) for port A and 1 (PortB) for port B.
    [ChipIndirectRegisterMap(typeof(Z80PioRegister), RegionName = "Written to the port", ChannelCount = PortCount, ChannelNames = new[] { "port A", "port B" })]
    public class Z80PIO : ChipBase, IIODevice, IIndirectRegisterFile, IRegisterRegionFilter
    {
        // Names of the two register maps.
        private const string StandardRegion = "Ports, B/A on A0";
        private const string AlternateRegion = "Ports, C/D on A0";

        private const int PortA = 0;
        private const int PortB = 1;
        private const int PortCount = 2;

        private const byte IcwEnableInt = 0x80;
        private const byte IcwMaskFollows = 0x10;

        /// <summary>Named delegate raised when the PIO's open-drain /INT line changes state (MAME <c>m_out_int_cb</c>).</summary>
        /// <param name="reserved">Reserved for parity with other Zilog daisy-chain chips — usually 0xFF.</param>
        /// <param name="level">Non-zero when /INT should be asserted, zero when cleared.</param>
        public delegate void PioInterruptPin(byte reserved, byte level);

        /// <summary>Named delegate raised when a port's output latches or computed pin values change (MAME <c>m_out_pa_cb</c> / <c>m_out_pb_cb</c>).</summary>
        /// <param name="portIndex">0 = port A, 1 = port B.</param>
        /// <param name="pins">Eight-bit value driven out of the port.</param>
        public delegate void PioPortOutput(byte portIndex, byte pins);

        /// <summary>Named delegate raised when a port's <c>RDY</c> handshake line transitions.</summary>
        /// <param name="portIndex">0 = port A, 1 = port B.</param>
        /// <param name="ready">New ready-line state.</param>
        public delegate void PioPortReady(byte portIndex, bool ready);

        /// <summary>Optional callback used to sample peripheral pins on CPU read (MAME <c>in_pa_cb</c> / <c>in_pb_cb</c>).</summary>
        /// <returns>Current 8-bit value present on the port input pins.</returns>
        public delegate byte PioReadPortPins();

        /// <summary>Raised when the emulated /INT line changes. Wire to your CPU's interrupt controller.</summary>
        public event PioInterruptPin? OnInterrupt;

        /// <summary>Raised when port outputs update. Used to drive printers, LEDs, bit-banged memory-mapped glue.</summary>
        public event PioPortOutput? OnPortOutput;

        /// <summary>Raised when a port's RDY line changes state, for handshake peripherals.</summary>
        public event PioPortReady? OnReady;

        /// <summary>Host-provided sampler for port A pins. Null = use latched input from <see cref="SetPortAInput"/>.</summary>
        public PioReadPortPins? ReadPortAPins { get; set; }

        /// <summary>Host-provided sampler for port B pins. Null = use latched input from <see cref="SetPortBInput"/>.</summary>
        public PioReadPortPins? ReadPortBPins { get; set; }

        private readonly PioPort[] _ports = new PioPort[PortCount];
        private readonly PioRegisterMap _registerMap;
        private readonly uint _startPort;
        private readonly uint _endPort;

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <summary>Construct a PIO on four consecutive ports (data A, data B, control A, control B) starting at <paramref name="startPort"/>.</summary>
        public Z80PIO(uint startPort, string name, PioRegisterMap registerMap = PioRegisterMap.Standard)
        {
            Name = name;
            _startPort = startPort;
            _endPort = startPort + 3;
            _registerMap = registerMap;
            _ports[PortA] = new PioPort(this, PortA);
            _ports[PortB] = new PioPort(this, PortB);
            Reset();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            for (int i = 0; i < PortCount; i++) _ports[i].Reset();
            CheckInterrupts();
        }

        /// <summary>Peripheral strobe input for port A (MAME <c>strobe_a</c>).</summary>
        public void StrobeA(bool state) => _ports[PortA].Strobe(state);

        /// <summary>Peripheral strobe input for port B (MAME <c>strobe_b</c>).</summary>
        public void StrobeB(bool state) => _ports[PortB].Strobe(state);

        /// <summary>Latch an input byte for port A when no live pin callback is attached.</summary>
        public void SetPortAInput(byte value) => _ports[PortA].SetInputLatch(value);

        /// <summary>Latch an input byte for port B when no live pin callback is attached.</summary>
        public void SetPortBInput(byte value) => _ports[PortB].SetInputLatch(value);

        /// <summary>Daisy-chain interrupt-acknowledge. Returns the pending vector byte if any, null otherwise.</summary>
        public byte? AcknowledgeInterrupt()
        {
            for (int index = 0; index < PortCount; index++)
            {
                PioPort port = _ports[index];
                if (port.InterruptPending)
                {
                    port.ClearPendingSetUnderService();
                    CheckInterrupts();
                    return port.Vector;
                }
            }
            return null;
        }

        /// <summary>Clear interrupt-under-service after a Z80 RETI.</summary>
        public void ReturnFromInterrupt()
        {
            for (int index = 0; index < PortCount; index++)
            {
                PioPort port = _ports[index];
                if (port.InterruptUnderService)
                {
                    port.ClearUnderService();
                    CheckInterrupts();
                    return;
                }
            }
        }

        /// <summary>Direct pin-side read of port A without CPU-read side effects.</summary>
        public byte ReadPortPinsA() => _ports[PortA].ReadPins();

        /// <summary>Direct pin-side read of port B without CPU-read side effects.</summary>
        public byte ReadPortPinsB() => _ports[PortB].ReadPins();

        /// <summary>Write a peripheral-driven input pattern to port A in bit-control mode.</summary>
        public void WritePortPinsA(byte data) => _ports[PortA].WriteMonitor(data);

        /// <summary>Write a peripheral-driven input pattern to port B in bit-control mode.</summary>
        public void WritePortPinsB(byte data) => _ports[PortB].WriteMonitor(data);

        /// <summary>CPU-side register read; uses <see cref="PioRegisterMap"/> to decode port (A/B) vs control.</summary>
        /// <param name="address">Bus address; the low two bits select port and data-vs-control per the register map.</param>
        /// <returns>Data-port value or combined ICW depending on the decoded register.</returns>
        public byte Read(uint address)
        {
            DecodeAddress(address, out int portIndex, out bool isControl);
            return isControl ? ControlRead() : _ports[portIndex].DataRead();
        }

        /// <summary>CPU-side register write; uses <see cref="PioRegisterMap"/> to decode port (A/B) vs control.</summary>
        /// <param name="address">Bus address; the low two bits select port and data-vs-control per the register map.</param>
        /// <param name="value">Byte to write — interpreted as data, ICW, or follow-on byte (mask / vector) depending on per-port state.</param>
        public void Write(uint address, byte value)
        {
            DecodeAddress(address, out int portIndex, out bool isControl);
            if (isControl) _ports[portIndex].ControlWrite(value);
            else _ports[portIndex].DataWrite(value);
        }

        /// <inheritdoc/>
        public bool HasRegisterRegion(string? regionName) => regionName switch
        {
            StandardRegion => _registerMap == PioRegisterMap.Standard,
            AlternateRegion => _registerMap == PioRegisterMap.Alternate,
            _ => true,
        };

        /// <summary>
        /// Reads a setting or a latch of a port, without touching its handshake.
        /// </summary>
        /// <param name="channel">
        /// 0 for port A, 1 for port B.
        /// </param>
        /// <param name="registerIndex">
        /// The register number.
        /// </param>
        /// <returns>
        /// The byte the chip keeps.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
            => (uint)channel < PortCount ? _ports[channel].PeekSetting((Z80PioRegister)registerIndex) : (byte)0;

        // ── IIODevice ──────────────────────────────────────────────────────

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => Read(port);

        /// <inheritdoc/>
        /// <remarks>
        /// A data read samples the pins and moves the RDY line. A peek does neither: it shows the input
        /// the chip took last, as asking the part on the pins could change that part.
        /// </remarks>
        public override byte PeekPort(uint port)
        {
            DecodeAddress(port, out int portIndex, out bool isControl);
            return isControl ? ControlRead() : _ports[portIndex].DataPeek();
        }

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => Write(port, value);

        // ── Internals exposed to nested PioPort ─────────────────────────────

        internal void InvokePortOutput(int portIndex, byte pins) => OnPortOutput?.Invoke((byte)portIndex, pins);
        internal void InvokeReady(int portIndex, bool ready) => OnReady?.Invoke((byte)portIndex, ready);

        internal byte SampleInputPins(int portIndex)
        {
            if (portIndex == PortA && ReadPortAPins != null) return ReadPortAPins();
            if (portIndex == PortB && ReadPortBPins != null) return ReadPortBPins();
            return _ports[portIndex].InputLatch;
        }

        internal void CheckInterrupts()
        {
            bool anyUnderService = _ports[PortA].InterruptUnderService || _ports[PortB].InterruptUnderService;
            bool assert = false;
            for (int index = 0; index < PortCount; index++)
            {
                PioPort p = _ports[index];
                if (!anyUnderService && p.InterruptEnabled && p.InterruptPending)
                {
                    assert = true;
                    break;
                }
            }
            OnInterrupt?.Invoke(0xFF, assert ? (byte)1 : (byte)0);
        }

        private void DecodeAddress(uint address, out int portIndex, out bool isControl)
        {
            uint rel = (address - _startPort) & 3u;
            if (_registerMap == PioRegisterMap.Standard)
            {
                portIndex = (int)(rel & 1u);
                isControl = (rel & 2u) != 0;
            }
            else
            {
                isControl = (rel & 1u) != 0;
                portIndex = (int)((rel >> 1) & 1u);
            }
        }

        private byte ControlRead() => (byte)((_ports[PortA].InterruptControlWord & 0xC0) | (_ports[PortB].InterruptControlWord >> 4));

        // ── Nested types ────────────────────────────────────────────────────

        private enum PioMode
        {
            Output = 0,
            Input = 1,
            Bidirectional = 2,
            BitControl = 3
        }

        private enum NextControlWord
        {
            Any = 0,
            Ior = 1,
            Mask = 2
        }

        private sealed class PioPort
        {
            private readonly Z80PIO _chip;
            private readonly int _index;

            private PioMode _mode;
            private NextControlWord _nextControlWord;
            private byte _input;
            private byte _output;
            private byte _ior;
            private bool _rdy;
            private bool _stb;
            private bool _ie;
            private bool _ip;
            private bool _ius;
            private byte _icw;
            private byte _vector;
            private byte _mask;
            private bool _match;

            public PioPort(Z80PIO chip, int index)
            {
                _chip = chip;
                _index = index;
            }

            public bool InterruptPending => _ip;
            public bool InterruptUnderService => _ius;
            public bool InterruptEnabled => _ie;
            public byte InterruptControlWord => _icw;
            public byte Vector => _vector;
            public byte InputLatch => _input;

            public void SetInputLatch(byte value) => _input = value;

            // For the chip browser: what the port keeps, changed by nothing here.
            public byte PeekSetting(Z80PioRegister register) => register switch
            {
                Z80PioRegister.Mode => (byte)_mode,
                Z80PioRegister.InputLines => _ior,
                Z80PioRegister.InterruptMask => _mask,
                Z80PioRegister.InterruptControl => _icw,
                Z80PioRegister.Vector => _vector,
                Z80PioRegister.OutputLatch => _output,
                Z80PioRegister.InputLatch => _input,
                _ => 0,
            };

            public void ClearPendingSetUnderService()
            {
                _ip = false;
                _ius = true;
            }

            public void ClearUnderService() => _ius = false;

            public void Reset()
            {
                SetMode((int)PioMode.Input);
                _icw = (byte)(_icw & 0x7F);
                _ie = false;
                _ip = false;
                _ius = false;
                _match = false;
                _ior = 0;
                _mask = 0xFF;
                _output = 0;
                SetRdy(false);
            }

            public void TriggerInterrupt()
            {
                _ip = true;
                _chip.CheckInterrupts();
            }

            private void SetRdy(bool state)
            {
                if (_rdy == state) return;
                _rdy = state;
                _chip.InvokeReady(_index, state);
            }

            private void SetMode(int mode)
            {
                switch (mode)
                {
                    case (int)PioMode.Output:
                        _chip.InvokePortOutput(_index, _output);
                        SetRdy(true);
                        _mode = PioMode.Output;
                        break;
                    case (int)PioMode.Input:
                        _mode = PioMode.Input;
                        break;
                    case (int)PioMode.Bidirectional:
                        if (_index == PortB)
                        {
                            Logger.Log($"{_chip.Name}: Port B invalid mode Bidirectional", Logger.LogLevel.Warning);
                        }
                        else
                        {
                            _mode = PioMode.Bidirectional;
                        }
                        break;
                    case (int)PioMode.BitControl:
                        if (_index == PortA || _chip._ports[PortA]._mode != PioMode.Bidirectional)
                        {
                            SetRdy(false);
                        }
                        _ie = false;
                        _chip.CheckInterrupts();
                        _match = false;
                        _nextControlWord = NextControlWord.Ior;
                        _mode = PioMode.BitControl;
                        break;
                }
            }

            public void Strobe(bool state)
            {
                if (_chip._ports[PortA]._mode == PioMode.Bidirectional)
                {
                    if (_rdy)
                    {
                        if (_stb && !state)
                        {
                            if (_index == PortA) _chip.InvokePortOutput(PortA, _output);
                            else _chip._ports[PortA]._input = _chip.SampleInputPins(PortA);
                        }
                        else if (!_stb && state)
                        {
                            TriggerInterrupt();
                            SetRdy(false);
                        }
                    }
                }
                else
                {
                    switch (_mode)
                    {
                        case PioMode.Output:
                            if (_rdy && !_stb && state)
                            {
                                TriggerInterrupt();
                                SetRdy(false);
                            }
                            break;
                        case PioMode.Input:
                            if (!state)
                            {
                                _input = _chip.SampleInputPins(_index);
                            }
                            else if (!_stb && state)
                            {
                                TriggerInterrupt();
                                SetRdy(false);
                            }
                            break;
                    }
                }
                _stb = state;
            }

            public byte ReadPins()
            {
                byte data = 0xFF;
                switch (_mode)
                {
                    case PioMode.Output:
                        data = _output;
                        break;
                    case PioMode.Bidirectional:
                        if (_index == PortA) data = _output;
                        break;
                    case PioMode.BitControl:
                        data = (byte)(_ior | (_output & (_ior ^ 0xFF)));
                        break;
                }
                return data;
            }

            public void WriteMonitor(byte data)
            {
                if (_mode != PioMode.BitControl) return;
                _input = data;
                byte combined = (byte)((_input & _ior) | (_output & ~_ior));
                byte mask = (byte)~_mask;
                bool match = false;
                combined &= mask;

                switch (_icw & 0x60)
                {
                    case 0x00: match = combined != mask; break;
                    case 0x20: match = combined != 0; break;
                    case 0x40: match = combined == 0; break;
                    case 0x60: match = combined == mask; break;
                }

                if (!_match && match && !_ius) _ip = true;

                _match = match;
                _chip.CheckInterrupts();
            }

            public void ControlWrite(byte data)
            {
                switch (_nextControlWord)
                {
                    case NextControlWord.Any:
                        if ((data & 1) == 0)
                        {
                            _vector = data;
                        }
                        else
                        {
                            switch (data & 0x0F)
                            {
                                case 0x0F:
                                    SetMode(data >> 6);
                                    break;
                                case 0x07:
                                    _icw = data;
                                    if ((_icw & IcwMaskFollows) != 0)
                                    {
                                        _ie = false;
                                        _ip = false;
                                        _chip.CheckInterrupts();
                                        _match = false;
                                        _nextControlWord = NextControlWord.Mask;
                                    }
                                    else
                                    {
                                        _ie = (_icw & IcwEnableInt) != 0;
                                        _chip.CheckInterrupts();
                                    }
                                    break;
                                case 0x03:
                                    _icw = (byte)((data & 0x80) | (_icw & 0x7F));
                                    _ie = (_icw & IcwEnableInt) != 0;
                                    _chip.CheckInterrupts();
                                    break;
                                default:
                                    Logger.Log($"{_chip.Name}: Port {_index} invalid control 0x{data:X2}", Logger.LogLevel.Warning);
                                    break;
                            }
                        }
                        break;
                    case NextControlWord.Ior:
                        _ior = data;
                        _ie = (_icw & IcwEnableInt) != 0;
                        _chip.CheckInterrupts();
                        _nextControlWord = NextControlWord.Any;
                        break;
                    case NextControlWord.Mask:
                        _mask = data;
                        _ie = (_icw & IcwEnableInt) != 0;
                        _chip.CheckInterrupts();
                        _nextControlWord = NextControlWord.Any;
                        break;
                }
            }

            public byte DataRead()
            {
                byte data = 0;
                switch (_mode)
                {
                    case PioMode.Output:
                        data = _output;
                        break;
                    case PioMode.Input:
                        if (!_stb) _input = _chip.SampleInputPins(_index);
                        data = _input;
                        SetRdy(false);
                        SetRdy(true);
                        break;
                    case PioMode.Bidirectional:
                        data = _input;
                        _chip._ports[PortB].SetRdy(false);
                        _chip._ports[PortB].SetRdy(true);
                        break;
                    case PioMode.BitControl:
                        _input = _chip.SampleInputPins(_index);
                        data = (byte)((_input & _ior) | (_output & (_ior ^ 0xFF)));
                        break;
                }
                return data;
            }

            // The byte DataRead gives, from the input latched last; nothing changes.
            public byte DataPeek()
            {
                switch (_mode)
                {
                    case PioMode.Output: return _output;
                    case PioMode.BitControl: return (byte)((_input & _ior) | (_output & (_ior ^ 0xFF)));
                    default: return _input;
                }
            }

            public void DataWrite(byte data)
            {
                switch (_mode)
                {
                    case PioMode.Output:
                        SetRdy(false);
                        _output = data;
                        _chip.InvokePortOutput(_index, _output);
                        SetRdy(true);
                        break;
                    case PioMode.Input:
                        _output = data;
                        break;
                    case PioMode.Bidirectional:
                        SetRdy(false);
                        _output = data;
                        if (!_stb)
                        {
                            _chip.InvokePortOutput(_index, data);
                        }
                        SetRdy(true);
                        break;
                    case PioMode.BitControl:
                        _output = data;
                        byte pins = (byte)(_ior | (_output & (_ior ^ 0xFF)));
                        _chip.InvokePortOutput(_index, pins);
                        break;
                }
            }
        }
    }
}
