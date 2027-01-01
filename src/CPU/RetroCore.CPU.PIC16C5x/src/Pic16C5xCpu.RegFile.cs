//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/cpu/pic16c5x/pic16c5x.cpp
//   license:BSD-3-Clause, copyright-holders:Tony La Porta
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using RetroCore.Common;

namespace RetroCore.CPU.PIC16C5x
{
    public partial class Pic16C5xCpu
    {
        // ────────────────────────────────────────────────────────────────────
        //  Data register file (Harvard data space)
        //
        //  Addresses 0..RamStart-1 are special-function registers with read/write
        //  side effects (the core registers + port address maps); addresses at and
        //  above RamStart are plain general-purpose RAM. Indirect addressing (file
        //  address 0 == INDF) resolves through FSR; on the banked parts (data_width
        //  != 5) direct addressing ORs in the FSR bank bits.
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Read a data-file register, applying indirect/banked address resolution and
        /// the special-function-register read side effects.
        /// </summary>
        /// <param name="addr">
        /// File address from the instruction (0x00-0x1F).
        /// </param>
        /// <returns>
        /// The register / RAM byte.
        /// </returns>
        internal byte GetRegfile(byte addr)
        {
            if (addr == 0)
            {
                addr = _regs.State.FSR; // indirect addressing (INDF) → FSR
            }
            else if (_profile.DataWidth != 5)
            {
                addr |= (byte)(_regs.State.FSR & 0x60); // FSR bits 6-5 bank the direct address
            }

            addr &= _profile.DataMask;

            switch (addr)
            {
                case 0: return 0;                                                   // INDF reading itself → 0
                case 1: return _regs.State.TMR0;                                    // tmr0_r
                case 2: return (byte)(_regs.State.PC & 0xFF);                        // pcl_r → low 8 bits of PC
                case 3: return (byte)_regs.State.STATUS;                             // status_r
                case 4: return (byte)(_regs.State.FSR | (byte)~_profile.DataMask);  // fsr_r → unused high bits read as 1
                case 5: return PortaR();
                case 6: return PortbR();
            }
            if (addr == 7 && _profile.PortCount >= 3) return PortcR();
            if (addr == 8 && _profile.PortCount >= 4) return PortdR(); // PIC1650 only

            return _fileRam[addr];
        }

        /// <summary>
        /// Write a data-file register, applying indirect/banked address resolution and
        /// the special-function-register write side effects.
        /// </summary>
        /// <param name="addr">
        /// File address from the instruction (0x00-0x1F).
        /// </param>
        /// <param name="data">
        /// Byte to store.
        /// </param>
        internal void StoreRegfile(byte addr, byte data)
        {
            if (addr == 0)
            {
                addr = _regs.State.FSR; // indirect addressing (INDF) → FSR
            }
            else if (_profile.DataWidth != 5)
            {
                addr |= (byte)(_regs.State.FSR & 0x60); // banking
            }

            addr &= _profile.DataMask;

            switch (addr)
            {
                case 0: return;                 // INDF writing itself → no-op (noprw)
                case 1: Tmr0W(data); return;    // tmr0_w
                case 2: PclW(data); return;     // pcl_w → computed jump
                case 3: StatusW(data); return;  // status_w
                case 4: _regs.State.FSR = (byte)(data & _profile.DataMask); return; // fsr_w
                case 5: PortaW(data); return;
                case 6: PortbW(data); return;
            }
            if (addr == 7 && _profile.PortCount >= 3) { PortcW(data); return; }
            if (addr == 8 && _profile.PortCount >= 4) { PortdW(data); return; } // PIC1650 only

            _fileRam[addr] = data;
        }

        /// <summary>
        /// Store an instruction's result to the destination selected by the opcode's
        /// d-bit: bit 5 set → store back to the file register, clear → store to W.
        /// </summary>
        /// <param name="addr">
        /// File address (used when the destination is the file register).
        /// </param>
        /// <param name="data">
        /// Result byte.
        /// </param>
        internal void StoreResult(byte addr, byte data)
        {
            if ((_regs.State.Opcode & 0x20) != 0)
            {
                StoreRegfile(addr, data);
            }
            else
            {
                _regs.State.W = data;
            }
        }

        // ── Special-function-register write side effects ─────────────────────

        /// <summary>
        /// TMR0 write: inhibit the timer for 2 cycles and clear the prescaler if it is assigned to TMR0.
        /// </summary>
        private void Tmr0W(byte data)
        {
            _regs.State.DelayTimer = 2; // increment inhibited for 2 cycles
            if ((_regs.State.OPTION & OptionBits.PSA) == 0)
            {
                _regs.State.Prescaler = 0; // prescaler assigned to TMR0 → cleared
            }
            _regs.State.TMR0 = data;
        }

        /// <summary>
        /// PCL write: a computed jump. The new PC takes its low 8 bits from
        /// <paramref name="data"/> and its page bits from STATUS PA, and the
        /// instruction costs an extra cycle.
        /// </summary>
        private void PclW(byte data)
        {
            SetPc((ushort)(((int)(_regs.State.STATUS & StatusBits.PA) << 4) | data));
            _regs.State.InstCycles++; // computed jumps take one extra cycle
        }

        /// <summary>
        /// STATUS write. On the GI parts the unused high bits are forced to 1; on the
        /// CMOS parts the TO and PD flags are preserved (only device logic changes
        /// them) while the rest are taken from <paramref name="data"/>.
        /// </summary>
        private void StatusW(byte data)
        {
            if (_profile.IsGI)
            {
                // GI parts force the unused high bits to 1.
                _regs.State.STATUS = (StatusBits)(byte)(data | (byte)~_profile.StatusMask);
            }
            else
            {
                // CMOS: TO and PD are device-controlled; the rest take the written value.
                const StatusBits keep = StatusBits.TO | StatusBits.PD;
                _regs.State.STATUS = (_regs.State.STATUS & keep) | ((StatusBits)data & ~keep);
            }
        }

        // ────────────────────────────────────────────────────────────────────
        //  I/O ports  (PORTA..PORTD read/write hooks)
        //
        //  GI NMOS parts (1650/1654/1655): wired-AND read (external pins AND output
        //  latch), full-width drive on write — there is no functional TRIS.
        //  CMOS parts (16C5x): tri-state read (input pins from the world, output pins
        //  from the latch) and the chip drives only the output pins.
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Sample external pin levels via the read hook; default 0xFF (open/high) so an unhooked read returns the output latch (read-back).
        /// </summary>
        private byte ReadPins(Pic16C5xPort port)
        {
            PortReadHandler? hook = OnPortRead;
            return hook != null ? hook(port) : (byte)0xFF;
        }

        private byte PortaR()
        {
            byte ext = ReadPins(Pic16C5xPort.PortA);
            int model = _profile.PicModel;
            if (model == 0x1650 || model == 0x1654)
            {
                return (byte)(ext & _regs.State.PortDataA); // GI wired-AND (8-bit)
            }
            if (model == 0x1655)
            {
                return (byte)(ext & 0x0F); // 1655: A is input-only, 4-bit
            }
            // CMOS: input pins read the world, output pins read the latch; 4-bit port A.
            byte data = ext;
            data &= _regs.State.PortTrisA;
            data |= (byte)(~_regs.State.PortTrisA & _regs.State.PortDataA);
            return (byte)(data & 0x0F);
        }

        private void PortaW(byte data)
        {
            int model = _profile.PicModel;
            if (model == 0x1650 || model == 0x1654)
            {
                OnPortWrite?.Invoke(Pic16C5xPort.PortA, data, 0x00); // GI drives full 8 bits (no tris)
            }
            else
            {
                data &= 0x0F; // 4-bit port A
                byte driven = (byte)(data & (byte)~_regs.State.PortTrisA & 0x0F);
                byte trisMask = (byte)(_regs.State.PortTrisA & 0x0F);
                OnPortWrite?.Invoke(Pic16C5xPort.PortA, driven, trisMask);
            }
            _regs.State.PortDataA = data;
        }

        private byte PortbR()
        {
            byte ext = ReadPins(Pic16C5xPort.PortB);
            int model = _profile.PicModel;
            if (model == 0x1650 || model == 0x1654)
            {
                return (byte)(ext & _regs.State.PortDataB); // GI wired-AND
            }
            if (model != 0x1655)
            {
                byte data = ext;
                data &= _regs.State.PortTrisB;
                data |= (byte)(~_regs.State.PortTrisB & _regs.State.PortDataB);
                return data;
            }
            return _regs.State.PortDataB; // 1655: B is output-only → read the latch
        }

        private void PortbW(byte data)
        {
            int model = _profile.PicModel;
            if (model == 0x1650 || model == 0x1654 || model == 0x1655)
            {
                OnPortWrite?.Invoke(Pic16C5xPort.PortB, data, 0x00); // GI drives full 8 bits
            }
            else
            {
                OnPortWrite?.Invoke(Pic16C5xPort.PortB, (byte)(data & (byte)~_regs.State.PortTrisB), _regs.State.PortTrisB);
            }
            _regs.State.PortDataB = data;
        }

        private byte PortcR()
        {
            byte ext = ReadPins(Pic16C5xPort.PortC);
            int model = _profile.PicModel;
            if (model == 0x1650 || model == 0x1655)
            {
                return (byte)(ext & _regs.State.PortDataC); // GI wired-AND
            }
            // CMOS 16C55 / 16C57
            byte data = ext;
            data &= _regs.State.PortTrisC;
            data |= (byte)(~_regs.State.PortTrisC & _regs.State.PortDataC);
            return data;
        }

        private void PortcW(byte data)
        {
            int model = _profile.PicModel;
            if (model == 0x1650 || model == 0x1655)
            {
                OnPortWrite?.Invoke(Pic16C5xPort.PortC, data, 0x00);
            }
            else
            {
                OnPortWrite?.Invoke(Pic16C5xPort.PortC, (byte)(data & (byte)~_regs.State.PortTrisC), _regs.State.PortTrisC);
            }
            _regs.State.PortDataC = data;
        }

        private byte PortdR()
        {
            byte ext = ReadPins(Pic16C5xPort.PortD);
            return (byte)(ext & _regs.State.PortDataD); // PIC1650 only — wired-AND
        }

        private void PortdW(byte data)
        {
            OnPortWrite?.Invoke(Pic16C5xPort.PortD, data, 0x00);
            _regs.State.PortDataD = data;
        }

        /// <summary>
        /// Execute the TRIS instruction: load the direction register for the selected
        /// port from W and re-drive the port. Only reachable on the CMOS parts (the GI
        /// parts decode TRIS as NOP). Port A's TRIS keeps its high nibble as input.
        /// </summary>
        /// <param name="portSelect">
        /// Low 3 bits of the opcode (5 = TRIS A, 6 = TRIS B, 7 = TRIS C).
        /// </param>
        internal void DoTris(int portSelect)
        {
            byte w = _regs.State.W;
            switch (portSelect)
            {
                case 5:
                    if (_regs.State.PortTrisA != w)
                    {
                        _regs.State.PortTrisA = (byte)(w | 0xF0); // 4-bit port A — high nibble stays input
                        byte driven = (byte)(_regs.State.PortDataA & (byte)~_regs.State.PortTrisA & 0x0F);
                        OnPortWrite?.Invoke(Pic16C5xPort.PortA, driven, (byte)(_regs.State.PortTrisA & 0x0F));
                        OnTrisChange?.Invoke(Pic16C5xPort.PortA, _regs.State.PortTrisA);
                    }
                    break;

                case 6:
                    if (_regs.State.PortTrisB != w)
                    {
                        _regs.State.PortTrisB = w;
                        OnPortWrite?.Invoke(Pic16C5xPort.PortB, (byte)(_regs.State.PortDataB & (byte)~_regs.State.PortTrisB), _regs.State.PortTrisB);
                        OnTrisChange?.Invoke(Pic16C5xPort.PortB, _regs.State.PortTrisB);
                    }
                    break;

                case 7:
                    if (_profile.PicModel == 0x16C55 || _profile.PicModel == 0x16C57)
                    {
                        if (_regs.State.PortTrisC != w)
                        {
                            _regs.State.PortTrisC = w;
                            OnPortWrite?.Invoke(Pic16C5xPort.PortC, (byte)(_regs.State.PortDataC & (byte)~_regs.State.PortTrisC), _regs.State.PortTrisC);
                            OnTrisChange?.Invoke(Pic16C5xPort.PortC, _regs.State.PortTrisC);
                        }
                    }
                    else
                    {
                        Illegal(); // models without a port C → TRIS C is illegal
                    }
                    break;

                default:
                    Illegal();
                    break;
            }
        }

        /// <summary>
        /// Log an illegal opcode; no trap on this family — the instruction simply does nothing.
        /// </summary>
        internal void Illegal()
        {
            Logger.Log($"[PIC16C5x] PC={_regs.State.PREVPC:X3}, illegal opcode = {_regs.State.Opcode:X4}", Logger.LogLevel.Error);
        }
    }
}
