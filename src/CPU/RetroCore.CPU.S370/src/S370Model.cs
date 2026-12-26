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
    /// The machine a core behaves as.
    /// </summary>
    /// <remarks>
    /// The two general models follow the architecture manuals only. Models of real machines
    /// (a 360/40, a 370/158, ...) are added when their own manuals have been read, because they
    /// differ in installed features and in instruction timing.
    /// </remarks>
    public enum S370Model
    {
        /// <summary>
        /// System/360 as described in GA22-6821-8: no control registers.
        /// </summary>
        System360 = 0,

        /// <summary>
        /// System/370 with 24-bit addresses as described in GA22-7000-4: 16 control registers.
        /// </summary>
        System370 = 1,
    }

    /// <summary>
    /// Groups of instructions and features a model can have.
    /// </summary>
    /// <remarks>
    /// The instruction table for a core holds only the instructions whose group the model has.
    /// Any other opcode runs as an operation exception, as on the real machine.
    /// </remarks>
    [Flags]
    public enum S370Facility : uint
    {
        /// <summary>
        /// No groups.
        /// </summary>
        None = 0,

        /// <summary>
        /// The standard instruction set (fixed point, logical, branching, status switching).
        /// </summary>
        Standard = 1 << 0,

        /// <summary>
        /// Packed decimal instructions (AP, SP, ZAP, CP, MP, DP, ED, EDMK, ...).
        /// </summary>
        Decimal = 1 << 1,

        /// <summary>
        /// Hexadecimal floating point and the four floating-point registers.
        /// </summary>
        FloatingPoint = 1 << 2,

        /// <summary>
        /// Storage keys and SET/INSERT STORAGE KEY.
        /// </summary>
        Protection = 1 << 3,

        /// <summary>
        /// The instructions System/370 added to the standard set (MVCL, CLCL, ICM, STCM, CLM, SRP, ...).
        /// </summary>
        System370Standard = 1 << 4,

        /// <summary>
        /// The 16 control registers and LOAD/STORE CONTROL.
        /// </summary>
        ControlRegisters = 1 << 5,

        /// <summary>
        /// Conditional swapping: COMPARE AND SWAP and COMPARE DOUBLE AND SWAP ("SW" in GA22-7000-4 Appendix C).
        /// </summary>
        CompareAndSwap = 1 << 6,

        /// <summary>
        /// Extended-precision floating point ("XP"): LRDR, MXR, MXDR, LRER, AXR, SXR, MXD.
        /// </summary>
        ExtendedFloatingPoint = 1 << 7,

        /// <summary>
        /// Direct control ("DC"): READ DIRECT and WRITE DIRECT.
        /// </summary>
        DirectControl = 1 << 8,

        /// <summary>
        /// Dynamic address translation ("TR"): LRA, PTLB, RRB, STNSM, STOSM.
        /// </summary>
        Translation = 1 << 9,

        /// <summary>
        /// CPU timer and clock comparator ("CK"): SCKC, STCKC, SPT, STPT.
        /// </summary>
        CpuTimerAndClockComparator = 1 << 10,

        /// <summary>
        /// PSW-key handling ("PK"): SPKA, IPK.
        /// </summary>
        PswKeyHandling = 1 << 11,

        /// <summary>
        /// Multiprocessing ("MP"): SIGP, SPX, STPX, STAP.
        /// </summary>
        Multiprocessing = 1 << 12,

        /// <summary>
        /// Input/output instructions (SIO, TIO, HIO, TCH and the System/370 forms).
        /// </summary>
        InputOutput = 1 << 13,

        /// <summary>
        /// Extended-control facility: PSW bit 12 selects the EC-mode PSW format (GA22-7000-4
        /// "EC Mode", page 32). Without it, bit 12 on a System/370 is a specification exception;
        /// on a System/360 bit 12 is the USASCII-8 bit instead.
        /// </summary>
        ExtendedControl = 1 << 14,

        /// <summary>
        /// The interval timer at location 80 (GA22-7000-4 page 49). Part of every System/370 CPU
        /// (Appendix A, page 249), so it cannot be removed from a System/370 profile; "an optional
        /// feature on some models" of System/360 (A22-6821-7 page 82). The general System/360
        /// model has it, as it has the other optional features.
        /// </summary>
        IntervalTimer = 1 << 15,

        /// <summary>
        /// Instruction extension, general instructions: instructions IBM defined after System/370
        /// (ESA/390 and z/Architecture) that work on 32-bit general registers and storage, made
        /// available in System/370 mode. OFF on every model by default; switched on with
        /// <see cref="S370ModelProfile.With"/>. Each instruction follows IBM's z/Architecture
        /// Principles of Operation, SA22-7832-13, chapter 7; the list is the one MVS 3.8J
        /// turnkey 5 (TK5) switches on (see the shared doc
        /// <c>architecture/s370-tk5-extra-instructions.md</c>).
        /// </summary>
        /// <remarks>
        /// System/370 has no ESA/390 addressing modes; this core runs these instructions as
        /// ESA/390 defines them for the 24-bit addressing mode (link information, relative
        /// addresses and address wrap all 24 bits). Operation codes 84 and 85 become BRANCH
        /// RELATIVE ON INDEX HIGH / LOW OR EQUAL with this group on, as in ESA/390; WRITE DIRECT
        /// and READ DIRECT are then not reachable.
        /// </remarks>
        InstructionExtension = 1 << 16,

        /// <summary>
        /// Instruction extension, hexadecimal floating point: the later HFP instructions (square
        /// root, multiply and add, the B3xx register forms, conversions to and from fixed point).
        /// OFF by default. Rows exist; the handlers are a later pass and stop the CPU loudly.
        /// </summary>
        HexFloatExtension = 1 << 17,

        /// <summary>
        /// Instruction extension, binary (IEEE) floating point and the floating-point-control
        /// register. OFF by default. Rows exist; the handlers are a later pass and stop the CPU
        /// loudly.
        /// </summary>
        BinaryFloatingPoint = 1 << 18,

        /// <summary>
        /// All three instruction-extension groups: what MVS 3.8J turnkey 5 asks of its CPU,
        /// apart from the emulator-only additions it also switches on (see the shared doc
        /// <c>architecture/s370-tk5-extra-instructions.md</c>, section "#2").
        /// </summary>
        TurnkeyInstructionExtensions = InstructionExtension | HexFloatExtension | BinaryFloatingPoint,

        /// <summary>
        /// Emulator-only extra, not IBM: operation code 75, the host TCP/IP instruction, which
        /// gives the program the host's sockets (<see cref="S370HostTcpIp"/>). OFF by default.
        /// With this alone the instruction is privileged (supervisor state only); add
        /// <see cref="HostTcpIpProblemState"/> to let problem-state programs use it as well.
        /// </summary>
        /// <remarks>
        /// The instruction comes from the emulator MVS 3.8J turnkey 5 was built for; it exists on
        /// no IBM machine. Built clean room from that emulator's published description (its
        /// README for the TCPIP instruction) with its source read as a specification only. Any
        /// program that may run it has the host's network access: see the CAUTION in the shared
        /// doc <c>architecture/s370-tk5-extra-instructions.md</c>.
        /// </remarks>
        HostTcpIp = 1 << 19,

        /// <summary>
        /// Emulator-only extra: the host TCP/IP instruction (<see cref="HostTcpIp"/>) also in the
        /// problem state. OFF by default. Has no effect without <see cref="HostTcpIp"/>. The
        /// socket libraries TK5 ships (the C socket library and the EZASMI interface) need it.
        /// </summary>
        HostTcpIpProblemState = 1 << 20,

        /// <summary>
        /// Emulator-only extra: DIAGNOSE code 8 passes a command line to the host
        /// (<see cref="S370Cpu.HostCommands"/>), which runs it if it is on the list of allowed
        /// commands (<see cref="S370Cpu.AllowedHostCommands"/>, empty by default) and hands the
        /// answer back to the program. OFF by default; DIAGNOSE then stops the CPU with "not
        /// modeled yet" as before (its meaning is model dependent).
        /// </summary>
        HostCommandDiagnose = 1 << 21,

        /// <summary>
        /// The groups and extras <see cref="S370ModelProfile.With"/> may add: the three
        /// instruction-extension groups and the three emulator-only extras.
        /// </summary>
        Optional = TurnkeyInstructionExtensions | HostTcpIp | HostTcpIpProblemState | HostCommandDiagnose,
    }

    /// <summary>
    /// Everything that differs between models: installed groups, registers and reset values.
    /// </summary>
    /// <remarks>
    /// <para><b>Timing.</b> The Principles of Operation gives no instruction times; each real
    /// model has its own timing manual. The two general models have no timing manual, so
    /// <see cref="HasInstructionTiming"/> is false and the core counts instructions only. It
    /// never charges a made-up number. Real models add a timing table when their manual is read.</para>
    /// </remarks>
    public sealed class S370ModelProfile
    {
        /// <summary>
        /// System/360: every opcode in the GA22-6821-8 list "Operation Codes" (page 154).
        /// </summary>
        /// <remarks>
        /// The general model has each feature that manual describes, optional ones included
        /// (decimal, floating point, protection, direct control). A real model that lacks one
        /// gets its own profile when its functional-characteristics manual is read.
        /// </remarks>
        private static readonly S370ModelProfile s_system360 = new S370ModelProfile(
            S370Model.System360,
            "System/360",
            S370Facility.Standard | S370Facility.Decimal | S370Facility.FloatingPoint | S370Facility.Protection
                | S370Facility.DirectControl | S370Facility.InputOutput | S370Facility.IntervalTimer);

        /// <summary>
        /// System/370: every opcode in GA22-7000-4 Appendix C "Instructions Arranged by Operation Code" (pages 262-265).
        /// </summary>
        /// <remarks>
        /// The general model has every optional feature that manual lists (extended floating
        /// point, direct control, translation, CPU timer and clock comparator, PSW-key handling,
        /// multiprocessing, conditional swapping). MVS 3.8J uses most of them.
        /// </remarks>
        private static readonly S370ModelProfile s_system370 = new S370ModelProfile(
            S370Model.System370,
            "System/370",
            S370Facility.Standard | S370Facility.Decimal | S370Facility.FloatingPoint | S370Facility.Protection
                | S370Facility.DirectControl | S370Facility.InputOutput
                | S370Facility.System370Standard | S370Facility.ControlRegisters | S370Facility.CompareAndSwap
                | S370Facility.ExtendedFloatingPoint | S370Facility.Translation
                | S370Facility.CpuTimerAndClockComparator | S370Facility.PswKeyHandling
                | S370Facility.Multiprocessing | S370Facility.ExtendedControl | S370Facility.IntervalTimer);

        /// <summary>
        /// Build a profile.
        /// </summary>
        /// <param name="model">
        /// Which model.
        /// </param>
        /// <param name="name">
        /// Its display name.
        /// </param>
        /// <param name="facilities">
        /// The installed groups.
        /// </param>
        private S370ModelProfile(S370Model model, string name, S370Facility facilities)
        {
            Model = model;
            Name = name;
            Facilities = facilities;
        }

        /// <summary>
        /// Which model this is.
        /// </summary>
        public S370Model Model { get; }

        /// <summary>
        /// Display name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The installed groups.
        /// </summary>
        public S370Facility Facilities { get; }

        /// <summary>
        /// True when the model has the 16 control registers.
        /// </summary>
        public bool HasControlRegisters => (Facilities & S370Facility.ControlRegisters) != 0;

        /// <summary>
        /// True when per-instruction times from the model's own timing manual are known.
        /// </summary>
        /// <remarks>
        /// False for both general models: their architecture manuals give no times.
        /// </remarks>
        public bool HasInstructionTiming => false;

        /// <summary>
        /// The profile for a model.
        /// </summary>
        /// <param name="model">
        /// The model.
        /// </param>
        /// <returns>
        /// Its profile.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// When <paramref name="model"/> is not a known model.
        /// </exception>
        public static S370ModelProfile Resolve(S370Model model)
        {
            switch (model)
            {
                case S370Model.System360: return s_system360;
                case S370Model.System370: return s_system370;
                default: throw new ArgumentOutOfRangeException(nameof(model), model, "Unknown System/360-370 model.");
            }
        }

        /// <summary>
        /// True when the model has every group in <paramref name="required"/>.
        /// </summary>
        /// <param name="required">
        /// The groups an instruction needs.
        /// </param>
        /// <returns>
        /// True when all are installed.
        /// </returns>
        public bool Has(S370Facility required) => (Facilities & required) == required;

        /// <summary>
        /// The same model with some optional groups taken out, for a machine whose feature set is
        /// a setting. Instructions of a removed group run as an operation exception, as on a
        /// real CPU without that feature (GA22-7000-4 Appendix C marks each optional group;
        /// for example SIGP, SPX, STPX and STAP list "Operation (if the multiprocessing feature
        /// is not installed)", pages 109-113).
        /// </summary>
        /// <param name="removed">The groups to take out.</param>
        /// <returns>A new profile; this one is unchanged.</returns>
        /// <exception cref="ArgumentException">When <paramref name="removed"/> includes <see cref="S370Facility.Standard"/>,
        /// or <see cref="S370Facility.IntervalTimer"/> on a System/370 (every System/370 CPU has one, GA22-7000-4 page 249).</exception>
        public S370ModelProfile Without(S370Facility removed)
        {
            if ((removed & S370Facility.Standard) != 0)
            {
                throw new ArgumentException("The standard instruction set cannot be removed.", nameof(removed));
            }

            if ((removed & S370Facility.IntervalTimer) != 0 && Model == S370Model.System370)
            {
                throw new ArgumentException("Every System/370 CPU has the interval timer (GA22-7000-4 Appendix A, page 249).", nameof(removed));
            }

            return new S370ModelProfile(Model, Name, Facilities & ~removed);
        }

        /// <summary>
        /// The same model with instruction-extension groups switched on. These groups are OFF on
        /// every model by default; a machine turns them on from a setting.
        /// </summary>
        /// <param name="added">
        /// The groups to add: any of <see cref="S370Facility.InstructionExtension"/>,
        /// <see cref="S370Facility.HexFloatExtension"/>, <see cref="S370Facility.BinaryFloatingPoint"/>
        /// and the emulator-only extras <see cref="S370Facility.HostTcpIp"/>,
        /// <see cref="S370Facility.HostTcpIpProblemState"/> and <see cref="S370Facility.HostCommandDiagnose"/>
        /// (all of them: <see cref="S370Facility.Optional"/>).
        /// </param>
        /// <returns>A new profile; this one is unchanged.</returns>
        /// <exception cref="ArgumentException">
        /// When <paramref name="added"/> holds any other group, or the model is System/360 (the
        /// extensions are later System/370-family instructions; ESA/390 and z/Architecture keep
        /// System/370's register and storage model, not System/360's).
        /// </exception>
        public S370ModelProfile With(S370Facility added)
        {
            if ((added & ~S370Facility.Optional) != 0)
            {
                throw new ArgumentException("Only the instruction-extension groups and the emulator-only extras can be added.", nameof(added));
            }

            if (Model != S370Model.System370 && added != S370Facility.None)
            {
                throw new ArgumentException("The instruction extensions exist for System/370 only.", nameof(added));
            }

            return new S370ModelProfile(Model, Name, Facilities | added);
        }

        /// <summary>
        /// Put the state into the model's power-on state.
        /// </summary>
        /// <param name="state">
        /// The state to reset.
        /// </param>
        /// <remarks>
        /// <para>This is POWER-ON. The other resets (System/360 system reset; System/370 CPU,
        /// initial CPU, program, initial program and system-clear reset) keep the general and
        /// floating-point registers and come with the interrupt and I/O plan.</para>
        /// <para><b>System/360</b> (GA22-6821-8 pages 122-123, "System Reset"): the CPU is stopped
        /// and pending interruptions are removed; the general and floating-point registers stay
        /// unchanged, and the PSW is unpredictable unless the CPU was waiting. The manual gives no
        /// power-on values, so this core chooses zero for all of them.</para>
        /// <para><b>System/370</b> (GA22-7000-4 pages 50-51, "Initial CPU Reset"): the PSW, the
        /// prefix, the CPU timer and the clock comparator are set to zero, and the control
        /// registers to their initial values from the table "Assignment of Control Register
        /// Fields" (page 37):</para>
        ///  - CR0 bits 24, 25, 26 (interval-timer, interrupt-key and external-signal masks) are one: <c>000000E0</c>.
        ///  - CR2 bits 0-31 (channel masks) are one: <c>FFFFFFFF</c>.
        ///  - CR14 bits 0, 1, 6 (check-stop control, synchronous-MCEL control, external-damage-report mask) are one: <c>C2000000</c>.
        ///  - CR15 bit 22 is one, the MCEL address 512: <c>00000200</c>.
        ///  - all other assigned fields are zero. Unassigned positions are unpredictable in the manual; this core chooses zero.
        /// <para>General and floating-point registers: power-on and system-clear reset clear them
        /// to zero "in most models" (pages 50-52); this core clears them.</para>
        /// </remarks>
        public void ApplyPowerOnReset(ref CpuStateS370 state)
        {
            state = default;

            if (HasControlRegisters)
            {
                state.CR0 = 0x000000E0;
                state.CR2 = 0xFFFFFFFF;
                state.CR14 = 0xC2000000;
                state.CR15 = 0x00000200;
            }
        }
    }
}
