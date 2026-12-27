//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The operations the <see cref="Nd3022Model"/> records in its chronological
    /// trace - one entry per TAG-OUT strobe, so tests can assert the ORDER of the
    /// mailbox protocol (busy before reset-activate, the two separate STATUS writes
    /// of the queue-empty exit, ...).
    /// </summary>
    public enum Nd3022Op
    {
        /// <summary>TAG 0: MAR bits 15-0 driven onto the dataway.</summary>
        ReadMarLs,

        /// <summary>TAG 200B: MAR bits 23-16 driven onto the dataway.</summary>
        ReadMarMs,

        /// <summary>TAG 1: dataway into MAR bits 15-0.</summary>
        WriteMarLs,

        /// <summary>TAG 201B: dataway into MAR bits 23-16.</summary>
        WriteMarMs,

        /// <summary>TAG 2: STATUS driven onto the dataway.</summary>
        ReadStatus,

        /// <summary>TAG 3: dataway into STATUS.</summary>
        WriteStatus,

        /// <summary>TAG 4: CONTROL driven onto the dataway.</summary>
        ReadControl,

        /// <summary>TAG 5: reset-activate strobe (acknowledge the activate line).</summary>
        ResetActivate,

        /// <summary>TAG 6/206B: DMA read of one ND-100 word at MAR (MAR increments).</summary>
        DmaRead,

        /// <summary>TAG 7/207B: DMA write of one ND-100 word at MAR (MAR increments).</summary>
        DmaWrite,
    }

    /// <summary>
    /// One recorded TAG-OUT transaction.
    /// </summary>
    public struct Nd3022TraceEntry
    {
        /// <summary>The operation.</summary>
        public Nd3022Op Op;

        /// <summary>The full TAG value that drove the strobe (bit 7 = MOST select).</summary>
        public int Tag;

        /// <summary>For DMA operations: the ND-100 word address (MAR before increment).</summary>
        public uint Address;

        /// <summary>The 16-bit value that crossed the dataway.</summary>
        public ushort Value;
    }

    /// <summary>
    /// A small model of the PCB 3022 (ND-100 side bus interface) as the microcode's
    /// TAG-OUT strobes see it: MAR, STATUS, CONTROL, and a word-addressed ND-100
    /// memory for the mailbox DMA. Records every strobe chronologically so the
    /// milestone tests can assert protocol ORDER, not just end state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Semantics per the byte-verified carve in
    /// <c>ND500-5015-MICROCODE-INTEGRATION.md</c> section 3 (TAG-OUT codes 0-7) and
    /// section 9 (STATUS bits). This is the milestone-2 test seam, NOT the full
    /// emulator card (`NDBusND500IF.cs` stays the production 3022; this model exists
    /// so the microword engine package has no dependency on the Emulated.HW tree).
    /// </para>
    /// <para>
    /// <b>MAR auto-increment on DMA (codes 6/7) is pinned by the microcode itself</b>:
    /// the header fetch (007615-007631) issues back-to-back TAG 6 strobes with no MAR
    /// rewrite in between and lands SENDE/X5CPU/X5ACT/MICFU on consecutive message
    /// words, and the fn-1 version answer (011431 via sub 007550) hits message HW 7
    /// only because the MICFU read at 007631 left MAR = base+7. Register accesses
    /// (codes 0-5) do NOT touch MAR.
    /// </para>
    /// <para>
    /// <b>TAG 5 (reset activate) does NOT drop the interface lock here.</b> The carve
    /// says STATUS bit 5 (5ILOCK) is set by the ND-100's LCON5 activate and dropped
    /// only by the microcode's UNLOCK microorder or the ND-100 itself. The production
    /// `NDBusND500IF.ProcessTagOut` clears InterfaceLocked on TAG 5, which contradicts
    /// that carve.
    /// </para>
    /// <para>
    /// <b>RESOLVED 2026-09-28 (plan item 3D.2): the two models diverge because the thing
    /// that should do the work does nothing.</b> The engine swallows the <c>UNLOCK</c>
    /// microorder (DSEL 1555B) as a no-op, so 5ILOCK is never dropped from the microcode
    /// side at all - and with that gone, SOMETHING has to drop it or the interface stays
    /// locked forever, which is exactly what the production card's TAG-5 clear is doing.
    /// Neither model is simply wrong; they are two responses to the same absence.
    /// </para>
    /// <para>
    /// Also corrected: "the normal mailbox exit 011421-011427 has NO UNLOCK" is not right.
    /// TWO microwords carry UNLOCK - <c>007775</c> and <c>011404</c> - and <c>011404</c>
    /// jumps to <c>011427</c>, i.e. straight INTO that exit. (The earlier reading came from
    /// grepping for <c>D,UNLOCK</c>; the disassembly spells it as a bare <c>UNLOCK</c>
    /// token with no <c>D,</c> prefix.)
    /// </para>
    /// <para>
    /// <b>Fix order:</b> make <c>UNLOCK</c> drop the bit, then the production TAG-5 clear
    /// becomes removable and both models agree with the carve. Counted for now
    /// (<c>CpuND500UC.UnlockWriteCount</c>) because dropping the bit changes the production
    /// boot path, which is env-gated and slow.
    /// </para>
    /// </remarks>
    public sealed class Nd3022Model : ITagOutSink
    {
        /// <summary>3022 STATUS bit 2: busy - the microcode is processing the queue.</summary>
        public const ushort StatusBusy = 1 << 2;

        /// <summary>3022 STATUS bit 3: finished - an answer is ready.</summary>
        public const ushort StatusFinished = 1 << 3;

        /// <summary>3022 STATUS bit 5: 5ILOCK - interface locked (activate taken).</summary>
        public const ushort StatusLocked = 1 << 5;

        /// <summary>
        /// The 24-bit memory address register - an ND-100 WORD address. Written by the
        /// ND-100 (LMAR5) before an activate; read/written by the microcode via TAG
        /// 0/200B and 1/201B; incremented by every DMA access (codes 6/7).
        /// </summary>
        public uint Mar;

        /// <summary>
        /// The 3022 STATUS register (RSTA5). The mailbox protocol drives bits 2
        /// (busy) and 3 (finished) through TAG 2/3 read-modify-writes.
        /// </summary>
        public ushort Status;

        /// <summary>
        /// The 3022 CONTROL register (LCON5) as the microcode reads it via TAG 4
        /// (the terminate handler decodes bits 6/8 - not exercised by milestone 2).
        /// </summary>
        public ushort Control;

        /// <summary>
        /// True from <see cref="Activate"/> until the microcode's TAG 5
        /// reset-activate strobe - the state of the activate line.
        /// </summary>
        public bool ActivatePending;

        /// <summary>
        /// The modeled ND-100 memory, word-addressed exactly like MAR. Out-of-range
        /// DMA throws - a mailbox walking off the staged message is a bug, never
        /// silently 0.
        /// </summary>
        public readonly ushort[] Nd100Memory;

        /// <summary>
        /// Chronological record of every TAG-OUT strobe, in execution order.
        /// </summary>
        public readonly List<Nd3022TraceEntry> Trace = new List<Nd3022TraceEntry>();

        /// <summary>
        /// Creates the model with an ND-100 memory of <paramref name="memoryWords"/>
        /// 16-bit words.
        /// </summary>
        /// <param name="memoryWords">
        /// The modeled ND-100 memory size in words (default 4096 - plenty for a
        /// mailbox message block).
        /// </param>
        public Nd3022Model(int memoryWords = 4096)
        {
            Nd100Memory = new ushort[memoryWords];
        }

        /// <summary>
        /// The ND-100 side of ACT50: point MAR at the message block, set the
        /// interface lock (LCON5 activate+lock), raise the activate line. The CPU-side
        /// S2 bit 5 is set by the caller - wiring the activate line into the CPU trap
        /// register is machine-integration territory, not this model's.
        /// </summary>
        /// <param name="messageWordAddress">
        /// The ND-100 word address of the first message in the chain.
        /// </param>
        public void Activate(uint messageWordAddress)
        {
            Mar = messageWordAddress & 0xFFFFFF;
            Status |= StatusLocked;     // LCON5 bit 2 = activate + lock (carve: ACT50)
            ActivatePending = true;
        }

        /// <inheritdoc/>
        public bool TagStrobe(int tag, ushort dataOut, out ushort dataIn)
        {
            if ((tag & 0x08) != 0)
            {
                // Bit 3 = "ND-100 interface if 0" (carve 10.2). No other unit is
                // modeled - surface it instead of guessing.
                throw new NotImplementedException(
                    $"TAG-OUT value {Convert.ToString(tag, 8)}B addresses a non-ND-100 unit (bit 3 set) - not modeled");
            }

            bool most = (tag & 0x80) != 0;
            int code = tag & 0x07;
            dataIn = 0;

            switch (code)
            {
                case 0:
                    // Read MAR, half selected by bit 7 (sub 007552/007553: LS first,
                    // then 200B for the MS bits 23-16).
                    dataIn = most ? (ushort)(Mar >> 16) : (ushort)Mar;
                    Record(most ? Nd3022Op.ReadMarMs : Nd3022Op.ReadMarLs, tag, Mar, dataIn);
                    return true;

                case 1:
                    // Write MAR half. MAR is 24 bits, so the MS half carries 8
                    // significant bits (the production 3022 masks to 0xFFFFFF too).
                    if (most)
                    {
                        Mar = (Mar & 0x00FFFFu) | ((uint)(dataOut & 0xFF) << 16);
                    }
                    else
                    {
                        Mar = (Mar & 0xFF0000u) | dataOut;
                    }
                    Record(most ? Nd3022Op.WriteMarMs : Nd3022Op.WriteMarLs, tag, Mar, dataOut);
                    return false;

                case 2:
                    dataIn = Status;
                    Record(Nd3022Op.ReadStatus, tag, 0, dataIn);
                    return true;

                case 3:
                    Status = dataOut;
                    Record(Nd3022Op.WriteStatus, tag, 0, dataOut);
                    return false;

                case 4:
                    dataIn = Control;
                    Record(Nd3022Op.ReadControl, tag, 0, dataIn);
                    return true;

                case 5:
                    // Reset activate = acknowledge the activate line. Deliberately
                    // does NOT clear StatusLocked - see the class remarks (carve vs
                    // NDBusND500IF contradiction).
                    ActivatePending = false;
                    Record(Nd3022Op.ResetActivate, tag, 0, 0);
                    return false;

                case 6:
                {
                    // DMA read of ONE ND-100 word at MAR; MAR increments (pinned by
                    // the back-to-back header reads 007624/007625/007630/007631).
                    uint address = Mar;
                    dataIn = Nd100Memory[address];
                    Record(Nd3022Op.DmaRead, tag, address, dataIn);
                    Mar = (Mar + 1) & 0xFFFFFF;
                    return true;
                }

                default:
                {
                    // Code 7: DMA write of ONE ND-100 word at MAR; MAR increments.
                    uint address = Mar;
                    Nd100Memory[address] = dataOut;
                    Record(Nd3022Op.DmaWrite, tag, address, dataOut);
                    Mar = (Mar + 1) & 0xFFFFFF;
                    return false;
                }
            }
        }

        private void Record(Nd3022Op op, int tag, uint address, ushort value)
        {
            Nd3022TraceEntry e;
            e.Op = op;
            e.Tag = tag;
            e.Address = address;
            e.Value = value;
            Trace.Add(e);
        }
    }
}
