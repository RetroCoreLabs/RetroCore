//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The CPU's part of initial program loading (GA22-7000-4 "Initial Program Loading", pages
    /// 54-55): load the PSW from location 0 once the IPL I/O operation has ended.
    /// </summary>
    public sealed partial class S370Cpu
    {
        /// <summary>
        /// The IPL I/O operation ended without exceptional conditions: the new PSW comes from
        /// locations 0-7 and the CPU proceeds under it (page 54). The machine passes the
        /// doubleword it read from absolute 0.
        /// </summary>
        /// <param name="psw">The doubleword at absolute location 0.</param>
        /// <returns>
        /// False when the PSW has a format error recognized while loading it (page 55: "the PSW
        /// loaded from location 0 has a format error"): the CPU then stays stopped and the
        /// machine leaves the load indicator on. True when the PSW is current and the CPU runs.
        /// </returns>
        /// <remarks>
        /// The format checks are the ones every introduced PSW gets
        /// (<see cref="PswFormatError"/>, page 34). The interruption-code and ILC fields of the
        /// loaded PSW are taken as they are: page 51 says these values "are not retained when a
        /// new PSW is introduced", so they carry no meaning. A wait PSW (bit 14) leaves the CPU in
        /// the wait state (page 55, "the CPU is placed in the wait state after the IPL procedure
        /// is completed").
        /// </remarks>
        public bool LoadIplPsw(ulong psw)
        {
            _regs.Psw = psw;
            if (PswFormatError("initial program loading", out bool stopped))
            {
                return false;
            }

            if (stopped) return true;
            ClearStopMode();
            PswIntroduced(0, false, "initial program loading");

            // "When the rate control is in the instruction-step setting, initial program loading
            // is completed with the loading of the new PSW" (GA22-7000-4 page 246): no
            // instruction runs, the CPU is in the stopped state with the IPL PSW current.
            if (_instructionStep)
            {
                EnterStopMode(RetroCore.CPU.Base.StopMode.STOP, "Initial program loading ended with the rate control at INSTRUCTION STEP", _regs.State.InstructionAddress);
            }

            return true;
        }

        /// <summary>
        /// Gets a value indicating whether the current PSW is in EC mode: bit 12 on with the
        /// extended-control facility installed. The machine uses it to place the IPL I/O address
        /// (2-3 in BC mode, 185-187 in EC mode, page 54).
        /// </summary>
        public bool ExtendedControlMode => _regs.State.PswBit12 && _regs.ExtendedControlInstalled;

        /// <summary>
        /// The early format checks of a PSW that has just become current (GA22-7000-4
        /// "Exceptions Associated with the PSW", page 34): an EC-mode PSW with a one in an
        /// unassigned bit, or bit 12 on a System/370 without the extended-control facility.
        /// </summary>
        /// <param name="by">What introduced it, for a stop message.</param>
        /// <param name="stopped">
        /// Always false now: bit 12 on a System/360 is the USASCII-8 mode bit, which is modeled
        /// (see <see cref="UsAscii8"/>, A22-6821-7 page 71). Kept for the callers.
        /// </param>
        /// <returns>True when the PSW has a format error.</returns>
        internal bool PswFormatError(string by, out bool stopped)
        {
            stopped = false;
            S370Registers r = _regs;
            ref CpuStateS370 s = ref r.State;
            if (!s.PswBit12) return false;
            if (r.ExtendedControlInstalled)
            {
                return (s.SystemMask & S370Registers.EcUnassignedSystemMask) != 0 || s.PswUnassignedBits != 0;
            }

            // System/360: bit 12 is the USASCII-8 bit, a valid PSW (A22-6821-7 page 71).
            // System/370 without the extended-control facility: a specification exception.
            return _profile.Has(S370Facility.System370Standard);
        }
    }
}
