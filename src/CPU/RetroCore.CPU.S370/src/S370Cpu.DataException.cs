//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The data exception with a data-exception code (DXC), used by the instruction-extension
    /// groups (COMPRESSION CALL, the compare-and-trap instructions and the binary floating-point
    /// instructions).
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> SA22-7832-13 "Data-Exception Code (DXC)", page 6-17: "a DXC is stored
    /// at location 147, and zeros are stored at locations 144-146", and the DXC is also placed
    /// in byte 2 of the floating-point-control register when the AFP-register control (control
    /// register 0 bit 45) is one.</para>
    /// <para><b>Choices this core makes for System/370</b> (IBM defines no System/370 mode
    /// for these instructions):</para>
    ///  - Locations 144-147 are written for data exceptions raised by extension instructions only. On System/370 these four bytes hold the translation-exception address, which is stored only on a translation exception, so a data exception does not overwrite a value the program needs. The System/370 decimal data exceptions are unchanged (no DXC; GA22-7000-4 has none).
    ///  - Locations 144-147 are written in EC mode only (PSW bit 12 one), as the reference implementation does in System/370 mode: a BC-mode interruption stores no extra information outside the old PSW (GA22-7000-4 page 34, the interruption code is in the BC PSW itself).
    ///  - There is no AFP-register control (System/370 control register 0 has no such bit and MVS 3.8J never sets one). The CPU behaves as if it were one whenever the binary floating-point group is installed: BFP instructions run, and the DXC also goes into the floating-point-control register. With the group not installed there is no floating-point-control register and only location 147 gets the code.
    /// </remarks>
    public sealed partial class S370Cpu
    {
        /// <summary>DXC 00: general operand (COMPRESSION CALL dictionary errors).</summary>
        internal const byte DxcGeneralOperand = 0x00;

        /// <summary>DXC FF: compare-and-trap (SA22-7832-13 page 6-17, CIT, CLFIT, CRT, CLRT).</summary>
        internal const byte DxcCompareAndTrap = 0xFF;

        /// <summary>
        /// True when the 12 additional floating-point (AFP) registers 1, 3, 5 and 7-15 exist:
        /// whenever the binary floating-point group is installed, as if the AFP-register-control
        /// bit (control register 0 bit 45) were one (SA22-7832-13 page 9-9). The floating-point
        /// register checks then accept every register number, and the extended pairs 0, 1, 4,
        /// 5, 8, 9, 12, 13. Store status still writes only registers 0, 2, 4, 6: the System/370
        /// save area (absolute 352-383) has room for those four only.
        /// </summary>
        internal bool AfpRegistersInstalled => _profile.Has(S370Facility.BinaryFloatingPoint);

        /// <summary>
        /// Raise a program interruption for a data exception with <paramref name="dxc"/>.
        /// </summary>
        /// <param name="dxc">The data-exception code.</param>
        internal void DataException(byte dxc)
        {
            if (_regs.State.PswBit12 && _regs.ExtendedControlInstalled) WriteAssigned32(144, dxc);
            if (_profile.Has(S370Facility.BinaryFloatingPoint))
            {
                _regs.State.FPC = (_regs.State.FPC & 0xFFFF00FFu) | ((uint)dxc << 8);
            }

            ProgramInterruption(S370ProgramInterruption.Data);
        }
    }
}
