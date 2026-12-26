//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Program-event recording, PER (GA22-7000-4 "Program-Event Recording", pages 39-44).
    /// </summary>
    /// <remarks>
    /// <para><b>Controls.</b> PER works only in EC mode, under PSW bit 1 (page 40). Control
    /// register 9 bits 0-3 pick the events (successful branching, instruction fetching, storage
    /// alteration, general-register alteration) and bits 16-31 the general registers watched;
    /// control registers 10 and 11 bits 8-31 hold the first and the last address of the
    /// storage area, which wraps from 16,777,215 to 0 (pages 40 and 42). PER is part of the
    /// translation feature (Appendix A, page 249), so it exists only when the model has
    /// <see cref="S370Facility.Translation"/> and the extended-control mode.</para>
    /// <para><b>When it is decided.</b> "A change to the PER mask in the PSW or to the PER
    /// control fields in control registers 9, 10, and 11 affects program-event recording
    /// starting with the execution of the immediately following instruction", and "the
    /// original values of the control bits determine whether a PER interruption occurs"
    /// (pages 40-41). So the PSW mask and the three control registers are read once, when the
    /// instruction starts, and those copies are used for the whole instruction.</para>
    /// <para><b>The interruption.</b> It is a program interruption taken after the instruction
    /// (page 40): bit 8 of the interruption code, the PER code at 150-151 (bits 0-3 of 150 in
    /// the bit positions of the control-register-9 event masks, the rest zero) and the PER
    /// address at 152-155 (zero byte, then the address of the instruction, or of EXECUTE when
    /// the instruction was its subject); the old PSW points at the next instruction (page 41).
    /// When the instruction also causes another program interruption, both are indicated in
    /// the one interruption code (page 41). After SUPERVISOR CALL the PER interruption comes
    /// immediately after the supervisor-call interruption (page 41).</para>
    /// <para><b>What is an event</b> (pages 42-44). Successful branching: one of BC, BCR, BAL,
    /// BALR, BCT, BCTR, BXH, BXLE passed control to its branch address. Instruction fetching:
    /// the first byte of the instruction, or of the EXECUTE subject, is in the area. Storage
    /// alteration: the CPU stored into the area for an instruction. Implied stores (interruption
    /// PSWs and codes, the interval-timer update, store status) are not monitored, and neither
    /// are channel stores or key changes. General-register alteration: a new value was placed
    /// into a watched register, equal to the old one or not. Every one of these is recorded
    /// where it happens (<see cref="SuccessfulBranch"/>, the storage write methods,
    /// <see cref="S370Registers.SetGeneral"/>), never worked out afterwards from the results,
    /// so a store or a register load of the same value still counts, as the manual says.</para>
    /// <para><b>Cost while PER is off.</b> <see cref="ExecuteOne"/> tests one field,
    /// <see cref="_perArmed"/>. The storage write methods test one field,
    /// <see cref="_perRecording"/>. <see cref="S370Registers.SetGeneral"/> ORs one bit into a
    /// mask with no test, and the branch handlers store one flag with no test.</para>
    /// <para><b>MVCL and CLCL.</b> At a unit boundary with a PER event already recognized, the
    /// PER interruption is taken there, with the old PSW and the PER address both pointing at
    /// the instruction, which then resumes. The manual allows this: "depending on the model, in
    /// certain situations, a PER condition may cause the execution of an interruptible
    /// instruction to be interrupted without an associated asynchronous condition" (page 41).
    /// It also gives the required order when an I/O, external or restart interruption is due
    /// at that point (PER first), and with a stop (PER before the stopped state).</para>
    /// <para><b>The debugger.</b> <see cref="_perArmed"/> is worked out again on every PSW the
    /// program or an interruption introduces, on every LOAD CONTROL, and at the start of every
    /// instruction that runs with PER. So a PSW or control register changed by hand in the
    /// debugger that turns PER off counts from the next instruction; one that turns PER on
    /// counts from the next PSW load, LOAD CONTROL or reset.</para>
    /// </remarks>
    public sealed partial class S370Cpu
    {
        /// <summary>Control register 9 bit 0: successful-branching event mask (page 40).</summary>
        public const uint PerEventBranch = 0x80000000;

        /// <summary>Control register 9 bit 1: instruction-fetching event mask.</summary>
        public const uint PerEventFetch = 0x40000000;

        /// <summary>Control register 9 bit 2: storage-alteration event mask.</summary>
        public const uint PerEventStorage = 0x20000000;

        /// <summary>Control register 9 bit 3: general-register-alteration event mask.</summary>
        public const uint PerEventRegister = 0x10000000;

        /// <summary>The four event masks of control register 9.</summary>
        private const uint PerEventMasks = 0xF0000000;

        /// <summary>Program-interruption code bit 8: a program event (page 41).</summary>
        private const int PerInterruptionCode = 0x0080;

        /// <summary>Location 150: the PER code (page 41).</summary>
        private const uint PerCodeLocation = 150;

        /// <summary>Location 152: zero, then the PER address in 153-155 (page 41).</summary>
        private const uint PerAddressLocation = 152;

        /// <summary>PSW bit 1, the PER mask, in the system-mask byte.</summary>
        private const int PswPerMask = 0x40;

        /// <summary>
        /// True when the PSW now in force enables PER (EC mode, bit 1) on a model that has it and
        /// control register 9 asks for at least one event: the next instruction runs with PER.
        /// Worked out by <see cref="RecomputePer"/>.
        /// </summary>
        private bool _perArmed;

        /// <summary>
        /// True while an instruction that started with PER enabled is running: the storage write
        /// methods record stores into the area. Cleared before the PER interruption is taken.
        /// </summary>
        private bool _perRecording;

        /// <summary>Control register 9 as it was when the instruction started.</summary>
        private uint _perCr9;

        /// <summary>First address of the area, control register 10 bits 8-31 at the start.</summary>
        private uint _perStart;

        /// <summary>Last address of the area, control register 11 bits 8-31 at the start.</summary>
        private uint _perEnd;

        /// <summary>
        /// The events recognized so far for the instruction, in the layout of the
        /// control-register-9 event masks (branching and register alteration are added when the
        /// code is built, from <see cref="_branched"/> and the register mask).
        /// </summary>
        private uint _perEvents;

        /// <summary>Instruction-length code of the instruction, kept for its PER interruption.</summary>
        private int _perIlc;

        /// <summary>
        /// Set by every successful branch (<see cref="SuccessfulBranch"/>), whether PER is on or
        /// not; cleared when an instruction starts with PER on.
        /// </summary>
        private bool _branched;

        /// <summary>Gets a value indicating whether the next instruction runs with program-event recording.</summary>
        public bool ProgramEventRecordingArmed => _perArmed;

        /// <summary>
        /// A branch instruction passes control to its branch address: load the instruction
        /// address and note the successful branch for PER (page 42).
        /// </summary>
        /// <param name="target">The branch address.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SuccessfulBranch(uint target)
        {
            _regs.State.InstructionAddress = target & AddressMask24;
            _branched = true;
        }

        /// <summary>
        /// Work out <see cref="_perArmed"/> from the PSW and control register 9: called for every
        /// PSW introduced, after LOAD CONTROL and after a reset.
        /// </summary>
        internal void RecomputePer()
        {
            ref CpuStateS370 s = ref _regs.State;
            SelectSpace();
            _perArmed = _perInstalled && s.PswBit12 && (s.SystemMask & PswPerMask) != 0 && (s.CR9 & PerEventMasks) != 0;
        }

        /// <summary>
        /// Run one instruction with PER: copy the controls, note an instruction-fetching event,
        /// run the handler, then take the PER interruption when an event was recognized and no
        /// other program interruption has already carried it.
        /// </summary>
        /// <param name="inst">The table entry.</param>
        /// <param name="instruction">The instruction bits.</param>
        /// <param name="address">Address of the instruction's first byte.</param>
        private void ExecuteWithPer(S370Instruction inst, ulong instruction, uint address)
        {
            ref CpuStateS370 s = ref _regs.State;

            // A PSW or control register 9 changed by hand in the debugger since the last check
            // may have turned PER off: look again (only on this path, never while PER is off).
            RecomputePer();
            if (!_perArmed)
            {
                if (inst.Privileged && s.ProblemState) ProgramInterruption(S370ProgramInterruption.PrivilegedOperation);
                else inst.Handler(this, instruction);
                return;
            }

            _perCr9 = s.CR9;
            _perStart = s.CR10 & AddressMask24;
            _perEnd = s.CR11 & AddressMask24;
            _perIlc = s.InstructionLengthCode;
            _perEvents = 0;
            _branched = false;
            _regs.AlteredGenerals = 0;
            _perRecording = true;
            PerFetched(address);

            if (inst.Privileged && s.ProblemState)
            {
                ProgramInterruption(S370ProgramInterruption.PrivilegedOperation);
            }
            else
            {
                inst.Handler(this, instruction);
            }

            if (!_perRecording) return;
            _perRecording = false;
            int code = PerCode();
            if (code == 0) return;

            // LOAD PSW or SUPERVISOR CALL that introduced a PSW with an error recognized as
            // soon as it becomes active: "the interruption code identifies both the PER
            // condition and the specification exception" (page 44, rule 5).
            int interruption = PerInterruptionCode;
            if (_invalidPswPending)
            {
                _invalidPswPending = false;
                interruption |= (int)S370ProgramInterruption.Specification;
            }

            PerInterruption(code, interruption);
        }

        /// <summary>
        /// The first byte of an instruction (or of the subject of EXECUTE) was fetched from
        /// <paramref name="address"/>: an instruction-fetching event when the byte is in the area
        /// (page 42).
        /// </summary>
        /// <param name="address">The first byte's address.</param>
        internal void PerFetched(uint address)
        {
            if ((_perCr9 & PerEventFetch) != 0 && PerInArea(address)) _perEvents |= PerEventFetch;
        }

        /// <summary>
        /// The CPU stored <paramref name="length"/> bytes at <paramref name="address"/> for an
        /// instruction: a storage-alteration event when any of them is in the area (page 42).
        /// Called by the storage write methods only while <see cref="_perRecording"/> is set.
        /// </summary>
        /// <param name="address">First byte stored (logical when translation is on).</param>
        /// <param name="length">Bytes stored, 1 to 4.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void PerStored(uint address, uint length)
        {
            if ((_perCr9 & PerEventStorage) == 0) return;
            for (uint n = 0; n < length; n++)
            {
                if (PerInArea((address + n) & AddressMask24))
                {
                    _perEvents |= PerEventStorage;
                    return;
                }
            }
        }

        /// <summary>
        /// True when <paramref name="address"/> is in the monitored area: from the starting
        /// address up to and including the ending address, wrapping at 16,777,215 when the
        /// start is above the end; all 24 bits compared (page 42).
        /// </summary>
        /// <param name="address">A 24-bit address.</param>
        /// <returns>True when monitored.</returns>
        private bool PerInArea(uint address)
        {
            if (_perStart <= _perEnd) return address >= _perStart && address <= _perEnd;
            return address >= _perStart || address <= _perEnd;
        }

        /// <summary>
        /// The PER code of the instruction so far, as stored at 150-151: event bits 0-3 of the
        /// halfword, the rest zero (page 41); 0 when no enabled event has occurred.
        /// </summary>
        /// <returns>The halfword.</returns>
        private int PerCode()
        {
            uint events = _perEvents;
            if (_branched && (_perCr9 & PerEventBranch) != 0) events |= PerEventBranch;
            if ((_perCr9 & PerEventRegister) != 0 && (_regs.AlteredGenerals & _perCr9 & 0xFFFFu) != 0) events |= PerEventRegister;
            return (int)(events >> 16);
        }

        /// <summary>
        /// A program interruption is being taken while the instruction runs with PER: the
        /// events recognized so far are indicated with it (page 41: "The interruption code on a
        /// program-event interruption may indicate concurrently a program event and another
        /// program-interruption condition").
        /// </summary>
        /// <param name="code">The interruption code; bit 8 is added when an event is indicated.</param>
        /// <returns>The code to store.</returns>
        /// <remarks>
        /// Events of a suppressed or nullified unit of operation are never recorded, because a
        /// handler checks its operands before it stores or loads anything; for a completed or
        /// terminated one what was done is indicated (page 43, rules 2-4).
        /// </remarks>
        private int PerWithProgramInterruption(int code)
        {
            _perRecording = false;
            int perCode = PerCode();
            if (perCode == 0) return code;
            StorePerInformation(perCode);
            return code | PerInterruptionCode;
        }

        /// <summary>
        /// Take a PER interruption that no other program interruption carried: code
        /// <paramref name="interruption"/>, the instruction's own ILC, the old PSW pointing at
        /// whatever the PSW holds now (the next instruction, or the interrupted MVCL/CLCL).
        /// </summary>
        /// <param name="perCode">The PER code for 150-151.</param>
        /// <param name="interruption">The interruption code: bit 8, plus a concurrent specification exception.</param>
        private void PerInterruption(int perCode, int interruption)
        {
            ref CpuStateS370 s = ref _regs.State;
            StorePerInformation(perCode);
            s.InstructionLengthCode = _perIlc;
            s.InterruptionCode = interruption;
            LastProgramInterruption = (S370ProgramInterruption)interruption;
            SwapPsw(ProgramOldPsw, ProgramNewPsw, ProgramCodeArea, "program");
        }

        /// <summary>
        /// Store the PER code at 150-151 and the PER address at 152-155 (zero byte, then the
        /// address of the instruction or of EXECUTE). Implied stores: not protected, not
        /// monitored, recorded as a change (pages 38, 41 and 43).
        /// </summary>
        /// <param name="perCode">The PER code.</param>
        private void StorePerInformation(int perCode)
        {
            WriteAssigned16(PerCodeLocation, (ushort)perCode);
            WriteAssigned32(PerAddressLocation, _regs.State.CurrentInstructionAddress & AddressMask24);
        }

        /// <summary>
        /// MVCL or CLCL is at a unit boundary: when a PER event has been recognized, take the PER
        /// interruption now (see the class remarks). The caller has set the PSW back to the
        /// instruction.
        /// </summary>
        /// <returns>True when the interruption was taken.</returns>
        private bool PerAtUnitBoundary()
        {
            if (!_perRecording) return false;
            int code = PerCode();
            if (code == 0) return false;
            _perRecording = false;
            PerInterruption(code, PerInterruptionCode);
            return true;
        }
    }
}
