//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Main-table I/O handlers: <c>IN A,(n)</c> and <c>OUT (n),A</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// On the Z80 these are 2-byte instructions with an 8-bit port address placed on the low byte of the 16-bit I/O
    /// bus; the high byte comes from the accumulator. Most Z80 systems treat it as a flat 256-port address space (A is
    /// typically 0), but some wire the accumulator half (A7..A0) too, so the full 16-bit port is formed: (A shifted
    /// left by 8) OR n.
    /// </para>
    /// <para>
    /// These do not touch any CPU flag. The ED-prefixed I/O instructions (IN r,(C), OUT (C),r, INI, INIR and so on) are
    /// registered with the ED table.
    /// </para>
    /// </remarks>
    public partial class Z80Instructionset
    {
        /// <summary>
        /// Register <c>IN A,(n)</c> / <c>OUT (n),A</c> into <see cref="RootTable"/>.
        /// </summary>
        private void RegisterPortIO()
        {
            AddRoot(0xDB, "IN A,(n)",   OpIN_A_n,   cycles: 11, operand: Z80OperandKind.Immediate8);
            AddRoot(0xD3, "OUT (n),A",  OpOUT_n_A,  cycles: 11, operand: Z80OperandKind.Immediate8);
        }

        private void OpIN_A_n()
        {
            // Port high byte from A, low byte from the immediate operand — the
            // way real Z80 silicon drives the 16-bit I/O bus.
            ushort port = (ushort)((_regs.State.A << 8) | (byte)_regs.Fetched!.OperandData);
            _regs.State.A = _bus.ReadIO(port);
        }

        private void OpOUT_n_A()
        {
            ushort port = (ushort)((_regs.State.A << 8) | (byte)_regs.Fetched!.OperandData);
            _bus.WriteIO(port, _regs.State.A);
        }
    }
}
