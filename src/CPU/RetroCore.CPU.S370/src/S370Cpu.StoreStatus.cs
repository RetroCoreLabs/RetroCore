//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Store status (GA22-7000-4 "Store Status", page 54), the system resets that include the
    /// channels (pages 50-53), and what this core does about machine checks (chapter
    /// "Machine-Check Handling", from page 171).
    /// </summary>
    /// <remarks>
    /// <para><b>Store status</b> places the current PSW and the program-addressable registers
    /// in fixed absolute locations (page 54):</para>
    ///  - CPU timer, 8 bytes at 216; clock comparator, 8 bytes at 224 (only with the CPU-timer
    ///    and clock-comparator feature; otherwise the locations stay unchanged).
    ///  - current PSW, 8 bytes at 256. In BC mode the instruction-length code is unpredictable
    ///    (this core stores 0) and the interruption code is stored as zero.
    ///  - prefix, 4 bytes at 264 (only with a prefix register, the multiprocessing feature).
    ///  - 268, the model-dependent word: no feature here needs it, so it stays unchanged.
    ///  - floating-point registers 0-6, 32 bytes at 352 (only with floating point).
    ///  - general registers 0-15, 64 bytes at 384; control registers 0-15, 64 bytes at 448.
    /// <para>The addresses are absolute: prefixing does not apply (page 96). The stores are not
    /// subject to protection (page 38) and are not program events (page 43). The registers do
    /// not change. Store status comes with the translation feature (Appendix A, page 249) and
    /// with the multiprocessing feature (page 50: "the store-status facility is provided in a
    /// CPU equipped for multiprocessing").</para>
    /// </remarks>
    public sealed partial class S370Cpu
    {
        /// <summary>Store-status save area: the CPU timer (page 54).</summary>
        private const uint StatusCpuTimer = 216;

        /// <summary>Store-status save area: the clock comparator.</summary>
        private const uint StatusClockComparator = 224;

        /// <summary>Store-status save area: the current PSW.</summary>
        private const uint StatusPsw = 256;

        /// <summary>Store-status save area: the prefix.</summary>
        private const uint StatusPrefix = 264;

        /// <summary>Store-status save area: floating-point registers 0, 2, 4 and 6.</summary>
        private const uint StatusFloatingRegisters = 352;

        /// <summary>Store-status save area: general registers 0-15.</summary>
        private const uint StatusGeneralRegisters = 384;

        /// <summary>Store-status save area: control registers 0-15.</summary>
        private const uint StatusControlRegisters = 448;

        /// <summary>BC-mode PSW bits 16-33: the interruption code and the instruction-length code.</summary>
        private const ulong BcPswCodeBits = (0xFFFFUL << 32) | (3UL << 30);

        /// <summary>
        /// True when this CPU accepted a stop-and-store-status order: the store-status function
        /// follows the stop (GA22-7000-4 page 98).
        /// </summary>
        private bool _storeStatusOnStop;

        /// <summary>
        /// Gets a value indicating whether the store-status facility is installed: part of the
        /// translation feature (GA22-7000-4 Appendix A, page 249) and of every CPU equipped for
        /// multiprocessing (page 50).
        /// </summary>
        public bool StoreStatusInstalled => _profile.Has(S370Facility.Translation) || _profile.Has(S370Facility.Multiprocessing);

        /// <summary>
        /// Gets what can raise a machine-check interruption in this core: nothing.
        /// </summary>
        /// <remarks>
        /// <para>"A machine check can be caused only by a machine malfunction and never by data
        /// or instructions" (GA22-7000-4 "Handling of Machine Checks", page 172). This core has
        /// no failing storage, registers, timers or channels, and nothing outside it can tell it
        /// that equipment failed, so no machine-check condition ever arises and the machine-check
        /// new PSW at 112 (hex 70, "Assigned Storage Locations") is never loaded. Nothing is made
        /// up to stand in for one.</para>
        /// <para>What the program can still see is kept as the manual gives it: PSW bit 13, the
        /// machine-check mask, is loaded and stored with every PSW; control register 14 (check-stop
        /// control, synchronous-MCEL control, the subclass masks in bits 4-7 and the report masks)
        /// and control register 15 (the MCEL address) are loaded and stored by LCTL and STCTL and
        /// take their initial values on initial CPU reset (page 37; <c>C2000000</c> and
        /// <c>00000200</c>). With no source, none of them changes what the CPU does.</para>
        /// </remarks>
        public string MachineCheckSources => "none: this core has no equipment that can fail";

        /// <summary>
        /// The operator's store-status function (store-status key, GA22-7000-4 page 247): "effective
        /// only when the CPU is in the stopped state".
        /// </summary>
        /// <returns>True when status was stored; false (nothing done) when the CPU is not stopped.</returns>
        /// <exception cref="InvalidOperationException">When the model has no store-status facility.</exception>
        public bool StoreStatus()
        {
            if (!StoreStatusInstalled)
            {
                throw new InvalidOperationException("This model has no store-status facility (GA22-7000-4 page 54; part of the translation and multiprocessing features, pages 50 and 249).");
            }

            if (!Stopped) return false;
            StoreStatusFunction();
            return true;
        }

        /// <summary>
        /// The store-status function itself (page 54); see the class remarks for the fields.
        /// </summary>
        private void StoreStatusFunction()
        {
            S370Registers r = _regs;
            ref CpuStateS370 s = ref r.State;
            if (_profile.Has(S370Facility.CpuTimerAndClockComparator))
            {
                WriteAbsolute64(StatusCpuTimer, (ulong)CpuTimer);
                WriteAbsolute64(StatusClockComparator, _clockComparator);
            }

            ulong psw = r.Psw;
            if (!(s.PswBit12 && r.ExtendedControlInstalled)) psw &= ~BcPswCodeBits;
            WriteAbsolute64(StatusPsw, psw);

            if (_profile.Has(S370Facility.Multiprocessing)) _bus.WriteMemory32(StatusPrefix, s.Prefix);

            if (_profile.Has(S370Facility.FloatingPoint))
            {
                WriteAbsolute64(StatusFloatingRegisters, s.FPR0);
                WriteAbsolute64(StatusFloatingRegisters + 8, s.FPR2);
                WriteAbsolute64(StatusFloatingRegisters + 16, s.FPR4);
                WriteAbsolute64(StatusFloatingRegisters + 24, s.FPR6);
            }

            for (int n = 0; n < 16; n++)
            {
                _bus.WriteMemory32(StatusGeneralRegisters + (uint)(4 * n), r.GetGeneral(n));
            }

            if (_profile.HasControlRegisters)
            {
                for (int n = 0; n < 16; n++)
                {
                    _bus.WriteMemory32(StatusControlRegisters + (uint)(4 * n), r.GetControl(n));
                }
            }

            // Every field is in absolute block 0: one change record covers them (page 38).
            _keys.Record(StatusPsw, true);
        }

        /// <summary>Store a doubleword at an absolute address below 512.</summary>
        /// <param name="absolute">The absolute address, on a doubleword boundary.</param>
        /// <param name="value">The doubleword.</param>
        private void WriteAbsolute64(uint absolute, ulong value)
        {
            _bus.WriteMemory32(absolute, (uint)(value >> 32));
            _bus.WriteMemory32(absolute + 4, (uint)value);
        }

        /// <summary>
        /// Program reset (page 51): I/O system reset in the configured channels, then CPU reset.
        /// With <paramref name="initial"/>, initial program reset: the same with initial CPU reset.
        /// </summary>
        /// <param name="initial">True for initial program reset.</param>
        /// <param name="by">What started it, for a stop message.</param>
        /// <returns>
        /// False when channels are attached that cannot be reset (they do not implement
        /// <see cref="IS370ChannelReset"/>): the CPU has then stopped with "not modeled yet" and
        /// nothing was reset.
        /// </returns>
        public bool ProgramReset(bool initial, string by)
        {
            IS370Channels? channels = Channels;
            if (channels != null)
            {
                if (channels is not IS370ChannelReset reset)
                {
                    StopFeatureNotModeled(by + ": the attached channels have no I/O system reset (they must implement IS370ChannelReset)");
                    return false;
                }

                reset.IoSystemReset();
            }

            if (initial) InitialCpuReset();
            else CpuReset();
            return true;
        }
    }
}
