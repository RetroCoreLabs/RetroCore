//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Ibm.Video.Vga
{
    /// <summary>
    /// VGA I/O-port surface — the CRTC / Sequencer / Graphics / Attribute index+data
    /// windows, the DAC access ports, the Miscellaneous-Output and Feature-Control
    /// registers, and the Input-Status registers the BIOS polls for retrace.
    /// </summary>
    public partial class IbmVgaCard
    {
        // ── IIODevice ──────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartPort => 0x3B0;

        /// <inheritdoc/>
        public uint EndPort => 0x3DF;

        /// <inheritdoc/>
        /// <remarks>
        /// The VGA occupies a sparse set of ports inside <c>0x3B0</c>-<c>0x3DF</c>:
        /// the colour and monochrome CRTC pairs, the Input-Status / Feature-Control
        /// ports, and the fixed <c>0x3C0</c>-<c>0x3CF</c> block (minus the unused
        /// <c>0x3CB</c> / <c>0x3CD</c>). Routing is by membership, not a contiguous
        /// span.
        /// </remarks>
        public bool IsMappedPort(uint port)
        {
            switch (port)
            {
                case (uint)VgaPort.CrtcIndexMono:
                case (uint)VgaPort.CrtcDataMono:
                case (uint)VgaPort.InputStatus1Mono:
                case (uint)VgaPort.AttributeIndexData:
                case (uint)VgaPort.AttributeDataRead:
                case (uint)VgaPort.MiscOutputWrite:
                case (uint)VgaPort.SequencerIndex:
                case (uint)VgaPort.SequencerData:
                case (uint)VgaPort.DacPelMask:
                case (uint)VgaPort.DacReadIndex:
                case (uint)VgaPort.DacWriteIndex:
                case (uint)VgaPort.DacData:
                case (uint)VgaPort.FeatureControlRead:
                case (uint)VgaPort.MiscOutputRead:
                case (uint)VgaPort.GraphicsIndex:
                case (uint)VgaPort.GraphicsData:
                case (uint)VgaPort.CrtcIndexColor:
                case (uint)VgaPort.CrtcDataColor:
                case (uint)VgaPort.InputStatus1Color:
                    return true;
                default:
                    return false;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Wakes the card first, so the raster counter is brought up to this moment before
        /// the status and sense bits are read from it.
        /// </remarks>
        public byte ReadPort(uint port)
        {
            _wake?.Invoke();
            return ReadPortImpl(port, peek: false);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Side-effect-free. Skips the three mutating reads: the Input-Status-1 read
        /// (which resets the Attribute-Controller flip-flop), the DAC data read (which
        /// advances the R/G/B phase and entry index), and is otherwise identical to
        /// <see cref="ReadPort"/>. Like a read, it brings the raster counter up to this
        /// moment first.
        /// </remarks>
        public override byte PeekPort(uint port)
        {
            _wake?.Invoke();
            return ReadPortImpl(port, peek: true);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The numbers are those of <see cref="VgaCardRegister"/>: bits 8 to 10 name the part of the card, bits 0 to 7
        /// the register in it. No index register and not the state of port 3C0 is changed.
        /// </remarks>
        public virtual byte PeekIndirectRegister(int channel, int registerIndex)
        {
            int number = registerIndex & 0xFF;
            switch (registerIndex >> 8)
            {
                case 0: return number < _crtc.Length ? _crtc[number] : (byte)0;
                case 1: return number < _seq.Length ? _seq[number] : (byte)0;
                case 2: return number < _gfx.Length ? _gfx[number] : (byte)0;
                case 3: return number < _attr.Length ? _attr[number] : (byte)0;
            }
            switch ((VgaCardRegister)registerIndex)
            {
                case VgaCardRegister.MiscellaneousOutput: return _miscOutput;
                case VgaCardRegister.FeatureControl: return _featureControl;
                case VgaCardRegister.InputStatus0: return GetInputStatus0();
                case VgaCardRegister.InputStatus1: return GetInputStatus1();
                case VgaCardRegister.CrtcAddress: return _crtcIndex;
                case VgaCardRegister.SequencerAddress: return _seqIndex;
                case VgaCardRegister.GraphicsAddress: return _gfxIndex;
                case VgaCardRegister.AttributeAddress:
                    return (byte)(_attrIndex | (_attrPaletteAddressSource ? (byte)VgaAttributeAddressBits.PaletteAddressSource : (byte)0));
                case VgaCardRegister.AttributeWriteState: return _attrFlipFlop ? (byte)1 : (byte)0;
                case VgaCardRegister.PelMask: return _dacPelMask;
                case VgaCardRegister.DacState: return _dacReading ? (byte)3 : (byte)0;
                case VgaCardRegister.DacReadAddress: return _dacReadIndex;
                case VgaCardRegister.DacWriteAddress: return _dacWriteIndex;
                case VgaCardRegister.DacComponent: return (byte)_dacRgbPhase;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            if (!DecodesPort(port))
            {
                return;
            }
            if (TryWriteExtensionPort(port, value))
            {
                return;
            }
            switch (port)
            {
                case (uint)VgaPort.CrtcIndexMono:
                case (uint)VgaPort.CrtcIndexColor:
                    _crtcIndex = value;
                    break;

                case (uint)VgaPort.CrtcDataMono:
                case (uint)VgaPort.CrtcDataColor:
                    WriteCrtc(_crtcIndex, value);
                    break;

                case (uint)VgaPort.AttributeIndexData:
                    WriteAttribute(value);
                    break;

                case (uint)VgaPort.MiscOutputWrite:
                    _miscOutput = value;
                    RecomputeConfig();
                    break;

                case (uint)VgaPort.SequencerIndex:
                    _seqIndex = (byte)(value & 0x1F);
                    break;

                case (uint)VgaPort.SequencerData:
                    if (_seqIndex < SeqRegisterCount)
                    {
                        _seq[_seqIndex] = value;
                        RecomputeConfig();
                    }
                    break;

                case (uint)VgaPort.DacPelMask:
                    _dacPelMask = value;
                    break;

                case (uint)VgaPort.DacReadIndex:
                    _dacReadIndex = value;
                    _dacRgbPhase = 0;
                    _dacReading = true;
                    break;

                case (uint)VgaPort.DacWriteIndex:
                    _dacWriteIndex = value;
                    _dacRgbPhase = 0;
                    _dacReading = false;
                    break;

                case (uint)VgaPort.DacData:
                    WriteDacData(value);
                    break;

                case (uint)VgaPort.InputStatus1Mono:
                case (uint)VgaPort.InputStatus1Color:
                    // Writing these ports addresses the Feature Control register.
                    _featureControl = value;
                    break;

                case (uint)VgaPort.GraphicsIndex:
                    _gfxIndex = (byte)(value & 0x0F);
                    break;

                case (uint)VgaPort.GraphicsData:
                    if (_gfxIndex < GfxRegisterCount)
                    {
                        _gfx[_gfxIndex] = value;
                        if (_gfxIndex is (byte)VgaGraphicsRegister.SetReset or (byte)VgaGraphicsRegister.EnableSetReset
                            or (byte)VgaGraphicsRegister.DataRotate or (byte)VgaGraphicsRegister.BitMask)
                        {
                            // These act on the write path only.
                            RecomputeWritePath();
                        }
                        else
                        {
                            RecomputeConfig();
                        }
                    }
                    break;

                default:
                    break;
            }
        }

        // ── Private — read dispatch ──────────────────────────────────────────────────

        private byte ReadPortImpl(uint port, bool peek)
        {
            if (!DecodesPort(port))
            {
                // Nothing drives the data bus: it floats high.
                return 0xFF;
            }
            if (TryReadExtensionPort(port, peek, out byte extension))
            {
                return extension;
            }
            switch (port)
            {
                case (uint)VgaPort.CrtcIndexMono:
                case (uint)VgaPort.CrtcIndexColor:
                    return _crtcIndex;

                case (uint)VgaPort.CrtcDataMono:
                case (uint)VgaPort.CrtcDataColor:
                    return _crtcIndex < CrtcRegisterCount ? _crtc[_crtcIndex] : (byte)0xFF;

                case (uint)VgaPort.AttributeIndexData:
                    // Reading 0x3C0 returns the Attribute index register (index + the
                    // palette-address-source bit). It does NOT toggle the flip-flop.
                    return (byte)((_attrIndex & 0x1F) | (_attrPaletteAddressSource ? 0x20 : 0x00));

                case (uint)VgaPort.AttributeDataRead:
                    return _attrIndex < AttrRegisterCount ? _attr[_attrIndex] : (byte)0xFF;

                case (uint)VgaPort.MiscOutputRead:
                    return _miscOutput;

                case (uint)VgaPort.SequencerIndex:
                    return _seqIndex;

                case (uint)VgaPort.SequencerData:
                    return _seqIndex < SeqRegisterCount ? _seq[_seqIndex] : (byte)0xFF;

                case (uint)VgaPort.DacPelMask:
                    return _dacPelMask;

                case (uint)VgaPort.DacReadIndex:
                    // DAC state: bits 0-1 = 0 (write) / 3 (read) per current access.
                    return (byte)(_dacReading ? 0x03 : 0x00);

                case (uint)VgaPort.DacWriteIndex:
                    return _dacWriteIndex;

                case (uint)VgaPort.DacData:
                    return ReadDacData(peek);

                case (uint)VgaPort.FeatureControlRead:
                    return _featureControl;

                case (uint)VgaPort.GraphicsIndex:
                    return _gfxIndex;

                case (uint)VgaPort.GraphicsData:
                    return _gfxIndex < GfxRegisterCount ? _gfx[_gfxIndex] : (byte)0xFF;

                case (uint)VgaPort.MiscOutputWrite:
                    // 0x3C2 read = Input Status 0.
                    return GetInputStatus0();

                case (uint)VgaPort.InputStatus1Mono:
                case (uint)VgaPort.InputStatus1Color:
                    if (!peek)
                    {
                        // Reading Input Status 1 resets the Attribute flip-flop to "index".
                        _attrFlipFlop = false;
                    }
                    return GetInputStatus1();

                default:
                    return 0xFF;
            }
        }

        // ── Private — register write helpers ─────────────────────────────────────────

        /// <summary>
        /// Write a CRTC register, honouring the R00-R07 write-protect bit (R11 bit 7).
        /// </summary>
        /// <param name="index">
        /// CRTC register index (R00-R18).
        /// </param>
        /// <param name="value">
        /// Byte to store.
        /// </param>
        private void WriteCrtc(byte index, byte value)
        {
            if (index >= CrtcRegisterCount)
            {
                return;
            }

            // R11 bit 7 protects the horizontal/vertical-total group R00-R07.
            bool protect = (_crtc[(int)VgaCrtcRegister.VerticalRetraceEnd] & 0x80) != 0;
            if (protect && index <= (byte)VgaCrtcRegister.Overflow)
            {
                // The end-horizontal-blanking R03 bit 7 is always writable even when
                // protected (it is not part of the protected timing image); but for
                // simplicity and safety we mirror the common behaviour of blocking the
                // whole R00-R07 group, which the BIOS clears the protect bit before
                // reprogramming anyway.
                return;
            }

            _crtc[index] = value;
        }

        /// <summary>
        /// Handle a write to the Attribute Controller index/data port (<c>0x3C0</c>),
        /// which alternates between selecting a register and writing its data under
        /// control of the internal flip-flop.
        /// </summary>
        /// <param name="value">
        /// Index byte (flip-flop clear) or data byte (flip-flop set).
        /// </param>
        private void WriteAttribute(byte value)
        {
            if (!_attrFlipFlop)
            {
                // Index phase: bits 0-4 = register index, bit 5 = palette address source.
                _attrIndex = (byte)(value & 0x1F);
                _attrPaletteAddressSource = (value & 0x20) != 0;
            }
            else
            {
                // Data phase.
                if (_attrIndex < AttrRegisterCount)
                {
                    _attr[_attrIndex] = value;
                }
            }
            _attrFlipFlop = !_attrFlipFlop;
        }

        /// <summary>
        /// Write one DAC palette component, advancing the R/G/B phase and rolling to
        /// the next entry after blue.
        /// </summary>
        /// <param name="value">
        /// 6-bit colour component (high 2 bits ignored).
        /// </param>
        private void WriteDacData(byte value)
        {
            int entry = _dacWriteIndex;
            _dac[entry * 3 + _dacRgbPhase] = (byte)(value & 0x3F);
            _dacRgbPhase++;
            if (_dacRgbPhase >= 3)
            {
                _dacRgbPhase = 0;
                RefreshDacArgb(entry);
                _dacWriteIndex++;
            }
        }

        /// <summary>
        /// Read one DAC palette component, advancing the R/G/B phase (unless peeking)
        /// and rolling to the next entry after blue.
        /// </summary>
        /// <param name="peek">
        /// True to read without advancing the access state machine.
        /// </param>
        /// <returns>
        /// The selected 6-bit colour component.
        /// </returns>
        private byte ReadDacData(bool peek)
        {
            int entry = _dacReadIndex;
            byte component = _dac[entry * 3 + _dacRgbPhase];
            if (!peek)
            {
                _dacRgbPhase++;
                if (_dacRgbPhase >= 3)
                {
                    _dacRgbPhase = 0;
                    _dacReadIndex++;
                }
            }
            return component;
        }

        /// <summary>
        /// Whether the card answers on a port with the current I/O address select bit.
        /// </summary>
        /// <remarks>
        /// IBM, PS/2 Hardware Interface Technical Reference, Video subsystem, Miscellaneous
        /// Output Register bit 0 (I/O Address Select): clear puts the CRT controller at 3B4h
        /// and 3B5h and Input Status 1 / Feature Control at 3BAh; set moves them to 3D4h,
        /// 3D5h and 3DAh. The other set is not decoded at all, so a second display card can
        /// sit there. IBM's VGA BIOS relies on it: at power-on it selects one set and writes
        /// a CRT controller register through the other, to find out whether a monochrome or a
        /// colour card is also fitted.
        /// </remarks>
        /// <param name="port">
        /// The I/O port.
        /// </param>
        /// <returns>
        /// False for a port of the set that is not selected; true otherwise.
        /// </returns>
        private bool DecodesPort(uint port)
        {
            bool colourSet = (_miscOutput & (byte)VgaMiscOutputBits.IoAddressSelect) != 0;
            switch (port)
            {
                case (uint)VgaPort.CrtcIndexMono:
                case (uint)VgaPort.CrtcDataMono:
                case (uint)VgaPort.InputStatus1Mono:
                    return !colourSet;
                case (uint)VgaPort.CrtcIndexColor:
                case (uint)VgaPort.CrtcDataColor:
                case (uint)VgaPort.InputStatus1Color:
                    return colourSet;
                default:
                    return true;
            }
        }

        /// <summary>
        /// Build the Input Status 0 byte (read 0x3C2).
        /// </summary>
        /// <returns>
        /// Bit 4 set when the monitor-sense comparator finds every colour line below the reference.
        /// </returns>
        private byte GetInputStatus0()
        {
            return SenseLinesBelowReference() ? (byte)VgaInputStatus0Bits.SwitchSense : (byte)0x00;
        }

        /// <summary>
        /// The monitor-sense comparator: whether every colour line is below the reference level.
        /// </summary>
        /// <remarks>
        /// <para>IBM, PS/2 Hardware Interface Technical Reference, Video subsystem, Input Status
        /// Register 0: bit 4 "is used by BIOS in determining the type of display attached". The
        /// BIOS loads DAC entry 0, waits for the visible part of a line and reads the bit.</para>
        /// <para>The DAC drives each line as a current. A line the monitor ends in 75 ohms is
        /// loaded at both ends and carries half the voltage of a line left open, so an open line
        /// counts double here. During blanking the DAC sends black on all three lines.</para>
        /// <para>Bit 7 (vertical retrace interrupt pending) is not modelled: this card raises no
        /// retrace interrupt, so it always reads 0.</para>
        /// </remarks>
        /// <returns>
        /// True when no line reaches <see cref="SenseReferenceLevel"/>.
        /// </returns>
        private bool SenseLinesBelowReference()
        {
            if (_displayDisabled)
            {
                return true;
            }
            int index = DacIndexAtBeam();
            int red = _dac[index * 3 + 0] & 0x3F;
            int green = _dac[index * 3 + 1] & 0x3F;
            int blue = _dac[index * 3 + 2] & 0x3F;
            switch (_monitor)
            {
                case VgaMonitorType.Colour:
                    break;
                case VgaMonitorType.Monochrome:
                    red *= 2;
                    blue *= 2;
                    break;
                default:
                    red *= 2;
                    green *= 2;
                    blue *= 2;
                    break;
            }
            return red < SenseReferenceLevel && green < SenseReferenceLevel && blue < SenseReferenceLevel;
        }

        /// <summary>
        /// Build the Input-Status-1 byte from the synthetic raster timing.
        /// </summary>
        /// <returns>
        /// Bit 0 set during blanking, bit 3 set during vertical retrace.
        /// </returns>
        private byte GetInputStatus1()
        {
            byte status = 0x00;
            if (_displayDisabled)
            {
                status |= (byte)VgaInputStatus1Bits.DisplayDisabled;
            }
            if (_inVerticalRetrace)
            {
                status |= (byte)VgaInputStatus1Bits.VerticalRetrace;
            }
            return status;
        }
    }
}
