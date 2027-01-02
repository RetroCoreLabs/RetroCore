//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.Chips.Motorola.ACIA.MC6850;
using RetroCore.Chips.Motorola.ADLC.MC6854;
using RetroCore.Chips.Motorola.Video.MC6845;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// SHEILA — the BBC Micro's internal memory-mapped I/O block at
    /// <c>$FE00-$FEFF</c>. A single <see cref="IMemoryDevice"/> that dispatches by
    /// the high nibble of the low address byte to the eight-plus chips that live
    /// behind this one window.
    /// </summary>
    /// <remarks>
    /// This is the textbook "Path C" composition case: many sub-chips share one
    /// contiguous bus window, so one dispatcher owns the window and forwards to the
    /// constituent chips rather than installing eight overlapping bus slots.
    ///
    /// SHEILA layout (see https://tobylobster.github.io/mos/mos/S-s3.html):
    ///  - $FE00-$FE07  MC6845 CRTC        (A0 = register-select vs data)
    ///  - $FE08-$FE0F  MC6850 ACIA        (cassette / RS-423 serial; A0 = status/ctrl vs data)
    ///  - $FE10-$FE17  Serial ULA         (stub — accepts writes)
    ///  - $FE18-$FE1F  INTOFF / station id (stub)
    ///  - $FE20-$FE2F  Video ULA          (<see cref="BbcVideoUla"/> — control $FE20 + palette $FE21)
    ///  - $FE30-$FE3F  ROMSEL             (low 4 bits select the sideways ROM bank; the B+ and the
    ///                 Master have a second paging register here, see <see cref="OnAccconWrite"/>)
    ///  - $FE40-$FE5F  System VIA         (keyboard, sound latch, screen-start, vsync)
    ///  - $FE60-$FE7F  User VIA           (printer port + user I/O)
    ///  - $FE80-$FE9F  Floppy controller  (Acorn 1770 — attached via <see cref="AttachFloppy"/>)
    ///  - $FEA0-$FEBF  68B54 ADLC         (Econet — <see cref="MC6854ADLC"/>, attached via <see cref="AttachAdlc"/>)
    ///  - $FEC0-$FEDF  uPD7002 ADC        (<see cref="Upd7002Adc"/> — analogue joystick; on the Master
    ///                 it is at $FE18-$FE1F instead, <see cref="AdcAtFe18"/>)
    ///  - $FEE0-$FEFF  Tube               (second processor — stub)
    ///
    /// The constituent VIAs must have their address ranges set to their BBC bases
    /// (<c>$FE40-$FE5F</c> / <c>$FE60-$FE7F</c>) by the machine; the VIA decodes its
    /// register from <c>(address - base) AND 0x0F</c>, so the upper-half mirror is
    /// handled by the chip.
    /// </remarks>
    [Chip(0,
        Name = "BBC paging and serial registers",
        Description = "The registers of the I/O page that belong to no chip of their own: ROM paging, memory paging and the serial ULA",
        Manufacturer = "Acorn",
        PartNumber = "SHEILA")]
    [ChipIndirectRegisterMap(typeof(SheilaRegister))]
    public sealed class Sheila : ChipBase, IMemoryDevice, IIndirectRegisterFile
    {
        /// <summary>
        /// Base of the SHEILA window.
        /// </summary>
        public const uint WindowStart = 0xFE00;

        /// <summary>
        /// Top of the SHEILA window (inclusive).
        /// </summary>
        public const uint WindowEnd = 0xFEFF;

        private readonly MC6845CRTC _crtc;
        private readonly MOS6522VIA _systemVia;
        private readonly MOS6522VIA _userVia;
        private readonly MC6850ACIA _acia;
        private readonly SidewaysRomBank _sidewaysRom;
        private readonly BbcVideoUla _videoUla;
        private readonly Upd7002Adc _adc;

        // Optional Acorn 1770 floppy controller (attached in the floppy phase).
        private IMemoryDevice? _floppy;

        // Optional Master 128 1770 controller. When set, the FDC is at $FE24 (control) +
        // $FE28-$FE2F (WD1770 registers) instead of the Model B / B+ $FE80-$FE9F window,
        // so $FE80-$FE9F reads back open bus and the $FE24/$FE28 block is carved out of
        // the Video ULA range. (Master DFS pokes $FE24/$FE28, not $FE84.)
        private BbcAcorn1770Interface? _masterFdc;

        // Optional MC6854 ADLC for Econet (attached in the Econet phase). Until attached,
        // $FEA0-$FEBF is the accepting stub that reads back $FE.
        private MC6854ADLC? _adlc;

        // Stub latches so reads of the (unmodelled) ULAs are deterministic.
        private byte _romSel;
        private byte _acccon;             // last ACCCON written ($FE34) — read back so RMW (TRB/TSB) works on the Master
        private byte _serialUlaControl;
        private ushort _memoryType;

        // The address bits that choose the second paging register within $FE30-$FE3F: it answers where
        // these bits are 01 ($FE34-$FE37), or, with bit 2 alone, where it is 1.
        private uint _accconMask = 0x0C;

        // Econet interrupt gate (Service Manual, October 1985, 5.11 and IC39): reading $FE20-$FE2F turns the
        // Econet interrupt ON, reading $FE18-$FE1F turns it OFF — the BBC's "dummy read" interrupt enable.
        private bool _econetIntEnabled;

        /// <summary>
        /// The Econet station number returned from <c>$FE18-$FE1F</c> (the STATID links).
        /// The links can make any value from 0 to 255 (Service Manual, October 1985, IC80).
        /// </summary>
        /// <remarks>
        /// The default <c>$FE</c> (254) is a choice of this emulator; set per machine config.
        /// </remarks>
        public byte EconetStationId { get; set; } = 0xFE;

        /// <summary>
        /// Gets or sets whether the ADC is at $FE18-$FE1F, as on the Master ("Analogue to
        /// Digital Converter" at hexadecimal 18, Master Reference Manual F.6), instead of $FEC0-$FEDF. Then
        /// $FE18-$FE1F is not INTOFF / the station number, and nothing answers at $FEC0-$FEDF (the
        /// Master's list names nothing there).
        /// </summary>
        public bool AdcAtFe18 { get; set; }

        /// <summary>
        /// True while the Econet interrupt (NMI) is enabled (toggled by the $FE20 / $FE18 dummy reads).
        /// </summary>
        public bool EconetInterruptEnabled => _econetIntEnabled;

        /// <summary>
        /// Raised when the Econet NMI mask flip-flop changes (INTON / INTOFF), so the machine re-evaluates the Econet NMI.
        /// </summary>
        /// <param name="enabled">
        /// The new INTON (true) / INTOFF (false) state.
        /// </param>
        public delegate void EconetInterruptEnableChanged(bool enabled);

        /// <summary>
        /// Raised on every INTON/INTOFF transition.
        /// </summary>
        public event EconetInterruptEnableChanged? OnEconetInterruptEnableChanged;

        /// <summary>
        /// Raised when a paging-control register in the <c>$FE30</c> block is written —
        /// used by the B+ / Master variants to drive the extra RAM paging (the Model B
        /// leaves these unwired, so the whole block stays plain ROMSEL).
        /// </summary>
        /// <param name="value">
        /// The byte written to the register.
        /// </param>
        public delegate void PagingRegisterWrite(byte value);

        /// <summary>
        /// Raised on a write to ROMSEL (<c>$FE30-$FE33</c> and its repeats) AFTER the sideways-bank
        /// select has been applied. The B+ uses it for the ROMSEL bit-7 private-RAM
        /// select (MemSel); the Master adds the bit-7 private-RAM select too.
        /// </summary>
        public event PagingRegisterWrite? OnRomSelWrite;

        /// <summary>
        /// Raised on a write to the ACCCON-style control register (<c>$FE34-$FE37</c>).
        /// Only fires when a variant has subscribed; while unsubscribed the
        /// <c>$FE34-$FE37</c> range stays part of the Model B's full-block ROMSEL
        /// mirror (real Model B hardware decodes ROMSEL across the whole <c>$FE30</c>
        /// block).
        /// </summary>
        /// <remarks>
        /// The B+ uses bit 7 for shadow-display enable, see <see cref="PagingChosenByA2"/>.
        /// </remarks>
        public event PagingRegisterWrite? OnAccconWrite;

        /// <summary>
        /// Gets or sets whether address bit 2 alone chooses between the two paging registers in
        /// <c>$FE30-$FE3F</c>, as on the B+: 0 = ROMSEL (<c>$FE30-$FE33</c>, <c>$FE38-$FE3B</c>),
        /// 1 = the shadow register (<c>$FE34-$FE37</c>, <c>$FE3C-$FE3F</c>). Acorn BBC Microcomputer
        /// Service Manual, October 1985, IC36 and IC39.
        /// </summary>
        public bool PagingChosenByA2
        {
            get => _accconMask == 0x04;
            set => _accconMask = value ? 0x04u : 0x0Cu;
        }

        /// <summary>
        /// Tells whether an address in <c>$FE30-$FE3F</c> reaches the second paging register.
        /// </summary>
        /// <param name="address">
        /// The address the processor gives.
        /// </param>
        /// <returns>
        /// <c>true</c> for the second register, <c>false</c> for ROMSEL.
        /// </returns>
        private bool IsAccconAddress(uint address) => OnAccconWrite != null && (address & _accconMask) == 0x04;

        /// <summary>
        /// Set the Econet NMI mask and notify on a transition (the "turn INTON on with an IRQ pending → delayed NMI" path).
        /// </summary>
        /// <param name="enabled">
        /// True = INTON (NMI enabled), false = INTOFF (masked).
        /// </param>
        private void SetEconetIntEnabled(bool enabled)
        {
            if (_econetIntEnabled == enabled) return;
            _econetIntEnabled = enabled;
            OnEconetInterruptEnableChanged?.Invoke(enabled);
        }

        /// <summary>
        /// Construct the SHEILA dispatcher over its constituent chips. The CRTC,
        /// ACIA, Video ULA and both VIAs must already be created; the VIAs must have
        /// had their address ranges set to the BBC bases (see remarks).
        /// </summary>
        /// <param name="crtc">
        /// The video address generator.
        /// </param>
        /// <param name="systemVia">
        /// The system VIA (keyboard, sound, screen start).
        /// </param>
        /// <param name="userVia">
        /// The user VIA (printer and user port).
        /// </param>
        /// <param name="acia">
        /// The serial chip for cassette and RS423.
        /// </param>
        /// <param name="sidewaysRom">
        /// The bank of paged ROMs that ROMSEL chooses from.
        /// </param>
        /// <param name="videoUla">
        /// The video ULA.
        /// </param>
        /// <param name="adc">
        /// The analogue to digital converter.
        /// </param>
        /// <param name="name">
        /// The name shown in the device lists.
        /// </param>
        public Sheila(
            MC6845CRTC crtc,
            MOS6522VIA systemVia,
            MOS6522VIA userVia,
            MC6850ACIA acia,
            SidewaysRomBank sidewaysRom,
            BbcVideoUla videoUla,
            Upd7002Adc adc,
            string name = "SHEILA")
        {
            Name = name;
            _crtc = crtc;
            _systemVia = systemVia;
            _userVia = userVia;
            _acia = acia;
            _sidewaysRom = sidewaysRom;
            _videoUla = videoUla;
            _adc = adc;
        }

        /// <summary>
        /// True when the user-port VIA at <c>$FE60-$FE7F</c> is fitted (Model B and up).
        /// The Model A shipped without it, so when this is false that range reads back
        /// open bus (<c>0xFF</c>) and ignores writes.
        /// </summary>
        public bool UserViaFitted { get; set; } = true;

        /// <summary>
        /// The last value written to ROMSEL (<c>$FE30</c>) — also the active sideways bank (low 4 bits).
        /// </summary>
        public byte RomSelValue => _romSel;

        /// <summary>
        /// The last value written to the Video ULA control register (<c>$FE20</c>).
        /// </summary>
        public byte VideoUlaControl => _videoUla.Control;

        /// <summary>
        /// Attach the Acorn 1770 floppy controller so SHEILA routes <c>$FE80-$FE9F</c>
        /// to it. Until attached, that range is an accepting stub.
        /// </summary>
        /// <param name="floppy">
        /// The floppy controller's bus-facing <see cref="IMemoryDevice"/> (the Acorn 1770 interface).
        /// </param>
        public void AttachFloppy(IMemoryDevice floppy) => _floppy = floppy;

        /// <summary>
        /// Attach the Master 128's 1770 controller so SHEILA routes its control register
        /// at <c>$FE24</c> and its WD1770 registers at <c>$FE28-$FE2F</c> (the Master
        /// layout), and leaves <c>$FE80-$FE9F</c> unmapped. Use this INSTEAD of
        /// <see cref="AttachFloppy"/> on the Master.
        /// </summary>
        /// <param name="fdc">
        /// The Master's 1770 interface.
        /// </param>
        public void AttachMasterFdc(BbcAcorn1770Interface fdc)
        {
            _masterFdc = fdc;
            fdc.IsMasterLayout = true;
        }

        /// <summary>
        /// Attach the MC6854 ADLC so SHEILA routes <c>$FEA0-$FEBF</c> (Econet) to it.
        /// Until attached, that range is an accepting stub returning <c>$FE</c>.
        /// </summary>
        /// <param name="adlc">
        /// The Econet ADLC.
        /// </param>
        public void AttachAdlc(MC6854ADLC adlc) => _adlc = adlc;

        // ── ChipBase ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            _romSel = 0;
            _acccon = 0;
            _serialUlaControl = 0;
            _econetIntEnabled = false;
            // The Video ULA is reset by the machine alongside the other chips.
        }

        // ── IMemoryDevice ────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => WindowStart;

        /// <inheritdoc/>
        public uint EndAddress => WindowEnd;

        /// <inheritdoc/>
        public uint Size => WindowEnd - WindowStart + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= WindowStart && address <= WindowEnd;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            // NOTE: $FE00-07 (CRTC) and $FE08-0F (ACIA) share high-nibble 0x0, and
            // $FE10-17 (serial ULA) / $FE18-1F (INTOFF) share high-nibble 0x1 — both
            // are split by bit 3, so those two nibbles need a sub-decode.
            switch (address & 0xF0)
            {
                case 0x00:
                    return (address & 0x08) == 0
                        ? _crtc.ReadByte(address)                       // $FE00-07 CRTC (A0)
                        : _acia.ReadByte(0xFE08u | (address & 1));      // $FE08-0F ACIA (A0)
                case 0x10:
                    if ((address & 0x08) == 0) return _serialUlaControl;        // $FE10-$FE17 serial ULA
                    if (AdcAtFe18) return _adc.ReadByte(address);               // Master: $FE18-$FE1F uPD7002 ADC
                    SetEconetIntEnabled(false);                                 // $FE18-$FE1F INTOFF (Econet NMI off)
                    return EconetStationId;                                     // + STATID (Econet station number)
                case 0x20:
                    if (_masterFdc != null)
                    {
                        // Master: $FE28-$FE2F = WD1770, $FE24-$FE27 = FDC control,
                        // $FE20-$FE23 = Video ULA (write-only → reads $FE). No Econet
                        // INTON here on the Master (that lives at $FE38).
                        if ((address & 0x08) != 0) return _masterFdc.ReadMasterRegister((int)(address & 0x03));
                        if ((address & 0x04) != 0) return _masterFdc.ReadMasterControl();
                        return 0xFE;
                    }
                    SetEconetIntEnabled(true);                                  // $FE20-$FE2F INTON (Econet NMI on)
                    return 0xFE;                                                // read returns $FE (the Video ULA is write-only)
                case 0x30:
                    // $FE34-$FE37 reads back ACCCON on variants that use it (the Master's
                    // MOS does a TRB $FE34 read-modify-write at reset); the rest of the
                    // block reads the ROMSEL latch.
                    if (IsAccconAddress(address)) return _acccon;
                    return _romSel;                                              // ROMSEL (write-only on HW; latch for tests)
                case 0x40:
                case 0x50: return _systemVia.ReadByte(address);                 // System VIA
                case 0x60:
                case 0x70: return UserViaFitted ? _userVia.ReadByte(address) : (byte)0xFF;   // User VIA (absent on Model A)
                case 0x80:
                case 0x90: return _floppy != null ? _floppy.ReadByte(address) : (byte)0xFF;  // FDC
                case 0xA0:
                case 0xB0: return _adlc != null ? _adlc.ReadByte(address) : (byte)0xFE;  // 68B54 ADLC (Econet)
                case 0xC0:
                case 0xD0: return AdcAtFe18 ? (byte)0xFE : _adc.ReadByte(address); // uPD7002 ADC (not on the Master)
                default: return 0xFE;                                            // Tube (stub)
            }
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            switch ((SheilaRegister)registerIndex)
            {
                case SheilaRegister.SerialUla: return _serialUlaControl;
                case SheilaRegister.RomSelect: return _romSel;
                case SheilaRegister.AccessControl:
                    if (OnAccconWrite == null) throw new NotSupportedException("this model has no memory paging register");
                    return _acccon;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address)
        {
            // Side-effect-free: forward to each chip's debug-safe peek; stubs return latches.
            switch (address & 0xF0)
            {
                case 0x00:
                    return (address & 0x08) == 0
                        ? _crtc.PeekByte(address)
                        : _acia.PeekByte(0xFE08u | (address & 1));
                case 0x10:
                    if ((address & 0x08) == 0) return _serialUlaControl;
                    return AdcAtFe18 ? _adc.PeekByte(address) : EconetStationId;
                case 0x20:
                    if (_masterFdc != null)
                    {
                        if ((address & 0x08) != 0) return _masterFdc.PeekMasterRegister((int)(address & 0x03));
                        if ((address & 0x04) != 0) return _masterFdc.ReadMasterControl();
                    }
                    return (byte)0xFE;
                case 0x30:
                    if (IsAccconAddress(address)) return _acccon;
                    return _romSel;
                case 0x40:
                case 0x50: return _systemVia.PeekByte(address);
                case 0x60:
                case 0x70: return UserViaFitted ? _userVia.PeekByte(address) : (byte)0xFF;
                case 0x80:
                case 0x90: return _floppy != null ? _floppy.PeekByte(address) : (byte)0xFF;
                case 0xA0:
                case 0xB0: return _adlc != null ? _adlc.PeekByte(address) : (byte)0xFE;
                case 0xC0:
                case 0xD0: return AdcAtFe18 ? (byte)0xFE : _adc.PeekByte(address);
                default: return 0xFE;
            }
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            switch (address & 0xF0)
            {
                case 0x00:
                    if ((address & 0x08) == 0) _crtc.WriteByte(address, value);          // $FE00-07 CRTC (A0)
                    else _acia.WriteByte(0xFE08u | (address & 1), value);                // $FE08-0F ACIA (A0)
                    break;
                case 0x10:
                    if ((address & 0x08) == 0) _serialUlaControl = value;                // $FE10 serial ULA
                    else if (AdcAtFe18) _adc.WriteByte(address, value);                  // Master: $FE18 ADC start
                    else SetEconetIntEnabled(false);                                     // $FE18 INTOFF (write strobe also masks)
                    break;
                case 0x20:
                    if (_masterFdc != null)
                    {
                        // Master: $FE28-$FE2F = WD1770, $FE24-$FE27 = FDC control, the
                        // rest ($FE20-$FE23) = Video ULA control / palette.
                        if ((address & 0x08) != 0) _masterFdc.WriteMasterRegister((int)(address & 0x03), value);
                        else if ((address & 0x04) != 0) _masterFdc.WriteMasterControl(value);
                        else _videoUla.WriteByte(address, value);
                        break;
                    }
                    _videoUla.WriteByte(address, value);                                 // Video ULA control / palette ($FE20/$FE21)
                    break;
                case 0x30:                                                               // ROMSEL / ACCCON block ($FE30-$FE3F)
                    // Sub-decode within the block. On a real Model B, ROMSEL is decoded
                    // across the whole $FE30-$FE3F mirror, so with no variant hooks
                    // wired EVERY write here selects the sideways bank (unchanged
                    // behaviour). The B+ / Master split it. Master: $FE34-$FE37 is the ACCCON
                    // paging register, the rest is ROMSEL. B+: address bit 2 chooses, in the
                    // whole block (Service Manual, October 1985, IC36 and IC39).
                    if (IsAccconAddress(address))
                    {
                        _acccon = value;                                                 // latch for read-back (TRB/TSB RMW)
                        OnAccconWrite?.Invoke(value);                                    // ACCCON / B+ shadow bit
                    }
                    else
                    {
                        _romSel = value;
                        _sidewaysRom.SetActiveBank(value & 0x0F);
                        OnRomSelWrite?.Invoke(value);                                    // ROMSEL (+ B+/Master MemSel bit 7)
                    }
                    break;
                case 0x40:
                case 0x50: _systemVia.WriteByte(address, value); break;                 // System VIA
                case 0x60:
                case 0x70: if (UserViaFitted) _userVia.WriteByte(address, value); break;   // User VIA (absent on Model A)
                case 0x80:
                case 0x90: _floppy?.WriteByte(address, value); break;                   // FDC
                case 0xA0:
                case 0xB0: _adlc?.WriteByte(address, value); break;                      // 68B54 ADLC (Econet)
                case 0xC0:
                case 0xD0: if (!AdcAtFe18) _adc.WriteByte(address, value); break;      // uPD7002 ADC (not on the Master)
                default: break;                                                          // Tube (stub)
            }
        }
    }
}
