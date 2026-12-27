namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// What a microcode run at a given <c>Mpc</c> means: still working, passing through a normal
    /// return, or genuinely stuck.
    /// </summary>
    public enum MicroOutcome
    {
        /// <summary>Ordinary execution - nothing special about this address.</summary>
        Running = 0,

        /// <summary>A word in the low-address block that a healthy run PASSES THROUGH: the
        /// subroutine-return tail, and the constant pool that EXUC sneak cycles target. Seeing one
        /// of these is not a failure.</summary>
        PassingThrough,

        /// <summary>A self-looping word that the run has now repeated enough times to call stuck.
        /// This is a real hang.</summary>
        SelfLoopHang,

        /// <summary>The <c>FATAL</c> word (octal 000102), repeated enough times to be stuck.</summary>
        Fatal,
    }

    /// <summary>
    /// The single authority on what the low control-store addresses mean, so no probe has to decide
    /// for itself what counts as a dead end.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists - it prevented a real, published-wrong finding</b></para>
    /// Every probe in this project used to test <c>mpc == 0x43 || mpc == 0x44 || mpc == 0x45</c> and
    /// call it "a DUMMY dead end". **All of them were wrong.** Read the words themselves, from
    /// <c>MICRO-5800-B30</c>:
    /// <code>
    /// 000100 TRAP     ALU,XOR AAP1,CLEAR ... COND,MSEXO JMP TRAP_SAM   ; the trap vector
    /// 000101 NOTHING  ALU,A   ...            COND,MSEXO JMP NOTHING    ; self-loop
    /// 000102 FATAL    ALU,FZRO ...           COND,MSEXO JMP FATAL      ; self-loop
    /// 000103 DUMMY    ALU,XOR ...            COND,MSEXO JMP DUMMY      ; self-loop
    /// 000104 DUMMY_2  ALU,XOR ...            COND,MSEXO JMP DUMMY_1    ; falls onward
    /// 000105 DUMMY_1  ALU,XOR ...            T,RETURN, T,POP           ; RETURNS
    /// 000106 DUMSC14  ALU,FZRO TYP,DR ...    COND,MSEXO JMP DUMSC14    ; self-loop
    /// </code>
    /// <c>DUMMY_1</c> RETURNS and <c>DUMMY_2</c> falls into it, so that pair is the ordinary return
    /// tail of a microcode subroutine call - and the whole block doubles as the constant pool that
    /// <c>EXUC</c> sneak cycles target to deposit a constant (<c>ADR_ATRAP</c> @0o17377 has
    /// <c>ABS_ADDR</c> = 0o103). A healthy trap run passes through 0o104/0o105 THREE times.
    /// <para>
    /// Because the old probes stopped on first sight, they reported healthy machines as dead, at the
    /// same point every time - which manufactured an "all five entries die identically (4, 1, 2, 3,
    /// 6 ticks)" invariance that was written up as a finding about the MACHINE. It was the detector.
    /// See friction lesson #37.
    /// </para>
    /// <para><b>Every self-loop here is CONDITIONAL on MSEXO</b></para>
    /// Even <c>DUMMY</c>, <c>NOTHING</c>, <c>FATAL</c> and <c>DUMSC14</c> only jump to themselves
    /// while <c>COND,MSEXO</c> holds; when it clears they fall through to the next word. So a SINGLE
    /// sighting of any of them proves nothing - a hang claim needs a REPEAT COUNT. That is why
    /// <see cref="Classify"/> takes <c>consecutiveSameMpc</c> and has no single-sample form.
    /// </remarks>
    public static class MicrocodeOutcomes
    {
        /// <summary><c>TRAP</c> (octal 000100) - the fixed trap vector into <c>TRAP_SAM</c>.</summary>
        public const ushort Trap = 0x40;

        /// <summary><c>NOTHING</c> (octal 000101) - self-loop.</summary>
        public const ushort Nothing = 0x41;

        /// <summary><c>FATAL</c> (octal 000102) - self-loop.</summary>
        public const ushort Fatal = 0x42;

        /// <summary><c>DUMMY</c> (octal 000103) - self-loop, and an EXUC constant-pool target.</summary>
        public const ushort Dummy = 0x43;

        /// <summary><c>DUMMY_2</c> (octal 000104) - falls into <see cref="Dummy1"/>. NOT a dead end.</summary>
        public const ushort Dummy2 = 0x44;

        /// <summary><c>DUMMY_1</c> (octal 000105) - <c>T,RETURN, T,POP</c>. NOT a dead end.</summary>
        public const ushort Dummy1 = 0x45;

        /// <summary><c>DUMSC14</c> (octal 000106) - self-loop.</summary>
        public const ushort Dumsc14 = 0x46;

        /// <summary>
        /// How many consecutive ticks at the same self-looping address are needed before calling it
        /// a hang. Generous on purpose: these words are conditional, and a couple of passes while a
        /// condition settles is normal.
        /// </summary>
        public const int SelfLoopHangThreshold = 8;

        /// <summary>
        /// True for the two words a healthy run legitimately passes through - the subroutine-return
        /// tail. Never treat these as a failure.
        /// </summary>
        /// <param name="mpc">The micro-program counter value.</param>
        /// <returns>True for <c>DUMMY_2</c> and <c>DUMMY_1</c>.</returns>
        public static bool IsReturnTail(ushort mpc)
        {
            return mpc == Dummy2 || mpc == Dummy1;
        }

        /// <summary>
        /// True for a word that jumps to ITSELF while its condition holds, so repeating it means a
        /// hang.
        /// </summary>
        /// <param name="mpc">The micro-program counter value.</param>
        /// <returns>True for <c>NOTHING</c>, <c>FATAL</c>, <c>DUMMY</c> and <c>DUMSC14</c>.</returns>
        public static bool IsSelfLooping(ushort mpc)
        {
            return mpc == Nothing || mpc == Fatal || mpc == Dummy || mpc == Dumsc14;
        }

        /// <summary>
        /// Classifies where a run currently is.
        /// </summary>
        /// <param name="mpc">
        /// The current micro-program counter.
        /// </param>
        /// <param name="consecutiveSameMpc">
        /// How many ticks in a row have now been observed at this same <paramref name="mpc"/>,
        /// counting this one. A caller that does not track this must pass 1, and will then never
        /// get a hang verdict - which is the correct, honest answer for a single sample.
        /// </param>
        /// <returns>
        /// The outcome. <see cref="MicroOutcome.SelfLoopHang"/> and <see cref="MicroOutcome.Fatal"/>
        /// are only ever returned once <see cref="SelfLoopHangThreshold"/> is exceeded.
        /// </returns>
        public static MicroOutcome Classify(ushort mpc, int consecutiveSameMpc)
        {
            if (IsReturnTail(mpc))
            {
                return MicroOutcome.PassingThrough;
            }

            if (IsSelfLooping(mpc) && consecutiveSameMpc > SelfLoopHangThreshold)
            {
                return mpc == Fatal ? MicroOutcome.Fatal : MicroOutcome.SelfLoopHang;
            }

            return MicroOutcome.Running;
        }

        /// <summary>
        /// The label for one of these addresses, for a report line.
        /// </summary>
        /// <param name="mpc">
        /// The micro-program counter value.
        /// </param>
        /// <returns>
        /// The microcode label, or <c>null</c> when the address is not one of the low block.
        /// </returns>
        public static string? LabelFor(ushort mpc)
        {
            switch (mpc)
            {
                case Trap: return "TRAP";
                case Nothing: return "NOTHING";
                case Fatal: return "FATAL";
                case Dummy: return "DUMMY";
                case Dummy2: return "DUMMY_2";
                case Dummy1: return "DUMMY_1";
                case Dumsc14: return "DUMSC14";
                default: return null;
            }
        }
    }
}
