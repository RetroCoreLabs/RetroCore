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

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// Literal and control instruction handlers (ANDLW, IORLW, XORLW, MOVLW, RETLW, CALL,
    /// GOTO, OPTION, SLEEP, CLRWDT, TRIS, plus the illegal-opcode handler).
    /// </summary>
    /// <remarks>
    /// The literal operations carry an 8-bit constant <c>k</c> (datasheet field
    /// <c>kkkkkkkk</c>) and operate on W. The control-transfer operations use the page
    /// preselect bits (STATUS&lt;7:5&gt; = PA2..PA0) to extend the program counter beyond
    /// the 9 bits an opcode can encode, and the two-deep hardware return stack for
    /// CALL / RETLW.
    ///
    /// OPTION / SLEEP / CLRWDT / TRIS are the "system" operations. On the GI parts (incl.
    /// the PIC1654S) those encodings decode as NOP and these handlers are never reached;
    /// they are live only on the CMOS PIC16C5x parts.
    ///
    /// CALL / RETLW notify the attached
    /// <see cref="RetroCore.Debugger.Abstractions.ICallStackTracker"/> (when
    /// present) so a debugger's call stack stays correct.
    /// </remarks>
    public partial class Pic16C5xInstructionset
    {
        /// <summary>
        /// ANDLW k — bitwise AND of W with an 8-bit literal.
        /// </summary>
        /// <remarks>
        /// Operation: (W) .AND. k → W.
        /// Status affected: Z.  Cycles: 1.  Encoding: <c>1110 kkkk kkkk</c>.
        /// </remarks>
        private void OpANDLW()
        {
            _regs.State.ALU = (byte)(Lit & _regs.State.W);
            _regs.State.W = _regs.State.ALU;
            CalcZeroFlag();
        }

        /// <summary>
        /// IORLW k — bitwise inclusive-OR of W with an 8-bit literal.
        /// </summary>
        /// <remarks>
        /// Operation: (W) .OR. k → W.
        /// Status affected: Z.  Cycles: 1.  Encoding: <c>1101 kkkk kkkk</c>.
        /// </remarks>
        private void OpIORLW()
        {
            _regs.State.ALU = (byte)(Lit | _regs.State.W);
            _regs.State.W = _regs.State.ALU;
            CalcZeroFlag();
        }

        /// <summary>
        /// XORLW k — bitwise exclusive-OR of W with an 8-bit literal.
        /// </summary>
        /// <remarks>
        /// Operation: (W) .XOR. k → W.
        /// Status affected: Z.  Cycles: 1.  Encoding: <c>1111 kkkk kkkk</c>.
        /// </remarks>
        private void OpXORLW()
        {
            _regs.State.ALU = (byte)(_regs.State.W ^ Lit);
            _regs.State.W = _regs.State.ALU;
            CalcZeroFlag();
        }

        /// <summary>
        /// MOVLW k — load an 8-bit literal into W.
        /// </summary>
        /// <remarks>
        /// Operation: k → W.
        /// Status affected: none.  Cycles: 1.  Encoding: <c>1100 kkkk kkkk</c>.
        /// </remarks>
        private void OpMOVLW()
        {
            _regs.State.W = Lit;
        }

        /// <summary>
        /// RETLW k — return from subroutine with a literal in W.
        /// </summary>
        /// <remarks>
        /// Operation: k → W; (top of stack) → PC. Pops the two-deep hardware return stack.
        /// A common datasheet idiom is a computed RETLW table (an ADDWF on PCL jumps into a
        /// run of RETLW constants — see the 342S0440-B jump tables).
        /// Status affected: none.  Cycles: 2.  Encoding: <c>1000 kkkk kkkk</c>.
        /// </remarks>
        private void OpRETLW()
        {
            _regs.State.W = Lit;
            ushort ret = _cpu.PopStack();
            _cpu.SetPc(ret);
            _cpu.CallStack?.OnReturn(_regs.State.PC);
        }

        /// <summary>
        /// CALL k — call a subroutine.
        /// </summary>
        /// <remarks>
        /// Operation: (PC + 1) → top of stack; then PC&lt;7:0&gt; ← k, PC&lt;8&gt; ← 0, and
        /// PC&lt;10:9&gt; ← STATUS page bits (PA1, PA2). Because bit 8 of the target is forced
        /// to 0, a CALL can only reach the lower 256 words of the selected page — the
        /// datasheet's "subroutines must begin in the first half of a page" restriction
        /// (here the target is masked with 0x6FF, which clears bit 8).
        /// Status affected: none.  Cycles: 2.  Encoding: <c>1001 kkkk kkkk</c>.
        /// </remarks>
        private void OpCALL()
        {
            uint callerPc = _regs.State.PREVPC;
            uint returnPc = _regs.State.PC; // PC was advanced to PREVPC+1 during fetch
            _cpu.PushStack(_regs.State.PC);
            ushort target = (ushort)((((int)(_regs.State.STATUS & StatusBits.PA) << 4) | Lit) & 0x6FF);
            _cpu.SetPc(target);
            _cpu.CallStack?.OnCall(callerPc, _regs.State.PC, returnPc);
        }

        /// <summary>
        /// GOTO k — unconditional branch.
        /// </summary>
        /// <remarks>
        /// Operation: PC&lt;8:0&gt; ← k (9-bit literal); PC&lt;10:9&gt; ← STATUS page bits
        /// (PA1, PA2). Unlike CALL there is no bit-8 restriction, so GOTO can reach the full
        /// 512-word page.
        /// Status affected: none.  Cycles: 2.  Encoding: <c>101k kkkk kkkk</c>.
        /// </remarks>
        private void OpGOTO()
        {
            ushort target = (ushort)(((int)(_regs.State.STATUS & StatusBits.PA) << 4) | (_regs.State.Opcode & 0x1FF));
            _cpu.SetPc(target);
        }

        /// <summary>
        /// OPTION — load the OPTION register from W (CMOS parts only).
        /// </summary>
        /// <remarks>
        /// Operation: (W) → OPTION. Only the defined bits load: T0CS (Timer0 clock source),
        /// T0SE (Timer0 edge), PSA (prescaler assignment), and PS&lt;2:0&gt; (prescaler rate).
        /// Status affected: none.  Cycles: 1.  Encoding: <c>0000 0000 0010</c>.
        /// </remarks>
        private void OpOPTION()
        {
            _regs.State.OPTION = (OptionBits)_regs.State.W & OptionBits.Defined;
        }

        /// <summary>
        /// SLEEP — enter the power-down (standby) state (CMOS parts only).
        /// </summary>
        /// <remarks>
        /// Operation: 0 → WDT and its prescaler; 1 → /TO; 0 → /PD; the oscillator stops.
        /// The part wakes on a watchdog timeout (or a reset). Clearing /PD is what parks this
        /// core in the SLEEP path of the execute loop until a wake event.
        /// Status affected: /TO (set), /PD (cleared).  Cycles: 1.  Encoding: <c>0000 0000 0011</c>.
        /// </remarks>
        private void OpSLEEP()
        {
            if ((_regs.State.CONFIG & ConfigBits.WDTE) != 0)
                _regs.State.WDT = 0;
            if ((_regs.State.OPTION & OptionBits.PSA) != 0)
                _regs.State.Prescaler = 0;
            _regs.State.STATUS |= StatusBits.TO;
            _regs.State.STATUS &= ~StatusBits.PD;
        }

        /// <summary>
        /// CLRWDT — clear the watchdog timer (CMOS parts only).
        /// </summary>
        /// <remarks>
        /// Operation: 0 → WDT; 0 → WDT prescaler (when the prescaler is assigned to the WDT);
        /// 1 → /TO; 1 → /PD. Used to "kick" the watchdog so it does not reset the device.
        /// Status affected: /TO (set), /PD (set).  Cycles: 1.  Encoding: <c>0000 0000 0100</c>.
        /// </remarks>
        private void OpCLRWDT()
        {
            _regs.State.WDT = 0;
            if ((_regs.State.OPTION & OptionBits.PSA) != 0)
                _regs.State.Prescaler = 0;
            _regs.State.STATUS |= StatusBits.TO;
            _regs.State.STATUS |= StatusBits.PD;
        }

        /// <summary>
        /// TRIS f — load the tri-state (direction) register of a port from W (CMOS parts only).
        /// </summary>
        /// <remarks>
        /// Operation: (W) → TRIS&lt;f&gt;, where the low 3 opcode bits select the port:
        /// 5 = port A, 6 = port B, 7 = port C. A 1 bit configures the corresponding pin as a
        /// high-impedance input; a 0 bit configures it as an output.
        /// Status affected: none.  Cycles: 1.  Encoding: <c>0000 0000 0fff</c> (f = 5/6/7).
        /// </remarks>
        private void OpTRIS()
        {
            _cpu.DoTris(_regs.State.Opcode & 0x07);
        }

        /// <summary>
        /// Illegal / undefined opcode — logged, no trap (matches the silicon, which simply does nothing).
        /// </summary>
        private void OpILLEGAL()
        {
            _cpu.Illegal();
        }
    }
}
