//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    /// <summary>
    /// Reads the fields of a message record in the shared memory, and SINTRAN's queue of
    /// processes that wait for the swapper. It only reads; nothing here changes the memory.
    /// </summary>
    public sealed class Nd500MessageReader
    {
        private readonly IServicerHost host;

        /// <summary>Creates a reader on the shared memory of a host.</summary>
        /// <param name="host">The card or station that owns the shared memory.</param>
        public Nd500MessageReader(IServicerHost host)
        {
            this.host = host;
        }

        /// <summary>The process number an activation message names (message halfword X5CPU).</summary>
        public ushort ReadMessageX5Cpu(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.X5CPU * 2));

        /// <summary>
        /// DIAGNOSTIC: SWMSG.SWPFU - the swapper function code SINTRAN's SWPDECODER decodes.
        /// <para>
        /// WHY THIS EXISTS. A run showed the swapper's MON 377B answered K=1 / FUNCV=0o1013
        /// ("Illegal monitor call number") 48 times out of 88, while two CONSECUTIVE calls with
        /// byte-identical by-reference arguments got opposite answers - so the field SINTRAN
        /// actually rejects on is NOT among the arguments we were logging. SWPDECODER is a GOSW
        /// on SWPFU, so this is that field. Log it beside every 377B and the discriminator stops
        /// being invisible.
        /// </para>
        /// </summary>
        public ushort ReadMessageSwpfu(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.SWPFU * 2));

        /// <summary>DIAGNOSTIC: SWMSG.SWPST - swapper status, read beside SWPFU.</summary>
        public ushort ReadMessageSwpst(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.SWPST * 2));

        /// <summary>Reads TRAPN (offset 0o16) from a message block.</summary>
        /// <remarks>
        /// WHY: SINTRAN's 5ACTSWAPPER computes the swapper's work reason as the HIGH BYTE of
        /// TRAPN (MP-P2-N500.NPL:2875-2883) - `SWPST := TRAPN SHZ -10`. Callers pack their MSW
        /// code in first: TRAPDECODER does `MSWPFAULT SHZ 10 + D` at 135361. Then 145047 writes
        /// TRAPN BACK AS THE LOW BYTE ONLY, so serving a message ERASES its reason - a second
        /// activation of the same message reads a zero high byte and yields fn 0 = MSWFI.
        /// Measured 2026-08-25: the run reaches SWPST=0x000A (MSWPFAULT, correctly packed and
        /// dispatched as idx 10) and later SWPST=0x0000, which sends the swapper into idx 0
        /// (free/finish) where it range-checks an id nobody set and stops with 0o2067.
        /// This reader exists to watch TRAPN go 0x0A26 -> 0x0026 at the moment it happens,
        /// because a gate-boundary dump samples the stripped value either way and cannot tell
        /// "never packed" from "packed then stripped".
        /// </remarks>
        public ushort ReadMessageTrapn(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.TRAPN * 2));

        /// <summary>
        /// Reads SPFLA (message word offset 0o143) - SINTRAN's CONTINUATION VECTOR.
        /// </summary>
        /// <remarks>
        /// WHY THIS MATTERS MORE THAN STOPR. The FIRST thing DECOMESS does is vector on this cell,
        /// BEFORE it ever looks at STOPR:
        ///
        ///   135161  T:=5MBBANK; *AAX SPFLA; LDATX; AAX -SPFLA
        ///   135165  IF A&gt;&lt;0 THEN A=:P FI      % GOTO ROUTINE ADDR FOUND IN SPFLAG
        ///   ...
        ///   135204  *AAX STOPR; LDATX          % the dispatch, only reached if SPFLA was 0
        ///   135210  IF A=MOCALL THEN CALL MCHANDLE
        ///   135221  ELSE IF A=TRAPCODE THEN CALL TRAPDECODER
        ///
        /// "A=:P" writes A into the PROGRAM COUNTER. So a NON-ZERO SPFLA makes DECOMESS jump to a
        /// parked routine and the STOPR dispatch NEVER EXECUTES - which would route a monitor-call
        /// stop anywhere at all, regardless of STOPR being correctly set to MOCALL(1).
        ///
        /// Continuations are expected to clear it on entry (INCLCK 137216, INFWRIT 142340,
        /// INFRRE 143113, INSMONCO 147334, INLDATREADY 136431; LNEWSWAP's error arm also clears it
        /// at 135555-135561). A stale non-zero value therefore means some continuation did not.
        ///
        /// WHY NOT TRAPN: measured TRAPN=0x0A26 and SWPST=0x0A are PROOF TRAPDECODER RAN, not a
        /// cause - TRAPDECODER packs the 0x0A itself at 135361-135364 and 5ACTSWAPPER strips it at
        /// 145047. DECOMESS never reads TRAPN at all. Writing TRAPN on our MOCALL stop would change
        /// nothing about the dispatch; it would be patching a fingerprint.
        ///
        /// OFFSET NOTE: the symbol is word offset 0o143 = 99 decimal, so the BYTE offset is 198
        /// (0xC6). A byte figure of 0x86 was quoted alongside the same octal symbol and does not
        /// follow from it (0x86 would be word 0o103); the octal symbol is used here.
        /// </remarks>
        public ushort ReadMessageSpfla(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + 99u * 2u); // 99 = 0o143 (C# has no octal literal)

        /// <summary>Reads NUMPA (0o12) - the halfword IMMEDIATELY AFTER STOPR.</summary>
        /// <remarks>
        /// DIAGNOSTIC PAIRING. SINTRAN stores N100A with STDTX - a DOUBLE - so it occupies 0o11
        /// AND 0o12 together, clobbering STOPR and NUMPA as a pair. So when STOPR shows an
        /// address-looking high halfword, NUMPA decides how it got there:
        ///   NUMPA = a plausible address LOW half  -> a 32-bit address write landed on the pair
        ///   NUMPA = a small sane argument count    -> only STOPR was disturbed, single halfword
        /// Different bugs, different places to look, one read to separate them.
        /// </remarks>
        public ushort ReadMessageNumpa(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.NUMPA * 2));

        /// <summary>Reads MCNO (0o13) - our MOCALL path writes the mon number here.</summary>
        public ushort ReadMessageMcno(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.MCNO * 2));

        /// <summary>Reads STOPR (0o11) - the cell DECOMESS dispatches on when SPFLA is zero.</summary>
        public ushort ReadMessageStopr(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.STOPR * 2));

        /// <summary>
        /// Reads the LOW halfword of the HSWPI double (offset 0o104 + 1).
        /// </summary>
        /// <remarks>
        /// Read the RAW halfword rather than going through a symbol: SWPIN (0o105) is the next entry
        /// in the symbol table and occupies the same slot as HSWPI's low half, so trusting the name
        /// here would name the wrong thing. See ReadMessageSwpinfo for why HSWPI is a double.
        /// </remarks>
        public ushort ReadMessageSwpinfoLow(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.SWPINFO * 2) + 2u);

        /// <summary>
        /// Reads HSWPI / SWPINFO (offset 0o104) from a message block - the swapper-info pointer.
        /// </summary>
        /// <remarks>
        /// A CLEAN DISCRIMINATOR FOR LNEWSWAP'S ERROR ARM. HSWPI is zeroed in exactly ONE place in
        /// the whole NPL - MP-P2-N500.NPL:135551, inside LNEWSWAP's "Error-answer from swapper?"
        /// branch ("*AAX HSWPI-SWPST; STZTX", followed at 135553 by SWPIN := 0). Its only other uses
        /// are a write at 133654 on the MSWSTART path and the read at LNEWSWAP's own entry
        /// (135470 "*AAX HSWPI; LDDTX", 135474 "IF D&gt;&lt;0 THEN" = "any proc currently served?").
        ///
        /// So it reads directly:
        ///   HSWPI == 0  -&gt; the error branch has run at least once, and LNEWSWAP is now entering its
        ///                  "no proc currently served" arm (self-reinforcing once it fires).
        ///   HSWPI != 0  -&gt; the error branch has NEVER run, and whatever is spinning is elsewhere.
        ///
        /// Measured to settle whether LNEWSWAP's error arm is the LED-FORTRAN-A01 MON 50B spin. It is
        /// worth having because SWPST is BIDIRECTIONAL - written at 145054 as the reason going TO the
        /// swapper, read at 135544 as the swapper's status coming BACK where non-zero means error -
        /// so a non-zero SWPST does NOT by itself prove the error arm ran. HSWPI does.
        /// </remarks>
        public ushort ReadMessageSwpinfo(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.SWPINFO * 2));

        /// <summary>
        /// Reads MICFU (offset 0o6) from a message block.
        /// </summary>
        /// <remarks>
        /// WHY THIS EXISTS. SINTRAN's swapper-activation path branches on this field FIRST:
        /// MP-P2-N500.NPL:145040 "IF 3SWMESS=D THEN", where D is the message MICFU - the load and
        /// the test sit adjacent at the sibling site 135601-135604 ("*MICFU@3 LDATX ; A=:D ;
        /// IF 3SWMESS=D"). 3SWMESS is MICFU 5.
        ///
        /// The two arms are NOT symmetric, and that asymmetry is the whole point:
        ///   MICFU == 5  -&gt; "message to swapper": the function comes from SWFUN. SWFUN has THREE
        ///                  references in the entire NPL (133640, 135607, 145043) and ALL THREE are
        ///                  LDATX loads - there is no store to it anywhere. SINTRAN never clears it;
        ///                  the ND-500 side owns it and is expected to write a fresh one per message.
        ///                  So this arm has NO self-clear.
        ///   otherwise   -&gt; trap arm (145045-145054): loads TRAPN, takes SWPST from its HIGH byte,
        ///                  then stores TRAPN back masked to its LOW byte. That masked store IS the
        ///                  close - serving a message erases its own reason, so a second activation
        ///                  reads a zero high byte and yields fn 0 instead of repeating.
        ///
        /// MEASURED on the LED-FORTRAN-A01 stall: TRAPN is only ever 0x0000 or 0x0026 across 133k
        /// samples and NEVER 0x0A26, so the strip is real and is not being undone. Yet SWPST reads
        /// 0x000A, which the trap arm cannot produce from a zero high byte. That contradiction points
        /// at the 3SWMESS arm being taken; this reader confirms or refutes it directly.
        ///
        /// ANSWER-IN-PLACE MAKES THIS OUR FIELD TO GET WRONG. The microcode answers a process's own
        /// activation message with N5STA:=3 and MICFU UNTOUCHED (which is why DECOMESS accepts any of
        /// 3MONCO/3TRACO/3START/3WMONCO and dispatches on STOPR instead). MICFU therefore INHERITS
        /// from whatever last activated that message - a process last activated as a swapper message
        /// still reads 5 when a later trap or monitor-call stop is posted into it. Note SINTRAN also
        /// writes MICFU on its own paths (133661 "3START; *MICFU@3 STATX", 135636 "3TRACO; ..."), so
        /// overwriting it after SINTRAN sets it is the same bug from the other end.
        /// </remarks>
        public ushort ReadMessageMicfu(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.MICFU * 2));

        /// <summary>Reads N5STA RAW - power-fail high bits NOT masked off.</summary>
        /// <remarks>
        /// RAW IS THE WHOLE POINT. Two SINTRAN guards disagree about the high bits and a
        /// masked dump hides exactly the difference:
        ///   MP-P2-N500.NPL:136015  `IF A/p000 &lt;&gt; 0 GO EMPTY` - the swap-wait FIFO drain
        ///     REFUSES to serve an entry with any power-fail bit set, and does so WITHOUT
        ///     advancing the fetch pointer, so that entry blocks the queue head indefinitely.
        ///   MP-P2-N500.NPL:135575  `IF A/77 = SWPPING` - LNEWSWAP masks the same bits off,
        ///     i.e. real SINTRAN EXPECTS them to be present and ignores them.
        /// So a message carrying stray high bits looks perfectly healthy to every masked read
        /// while silently failing the drain. We preserve the 160000B bits on answer by design;
        /// this reader is here to prove we never SET one that SINTRAN did not.
        /// </remarks>
        public ushort ReadMessageN5StaRaw(uint msgByteAddress)
            => host.ReadNd100Word(msgByteAddress + (uint)(N5MessageOffsets.N5STA * 2));

        /// <summary>
        /// Byte address of the swap-fifo header once ScanForSwapFifoHeader has confirmed it,
        /// else 0. NOT a constant: it is discovered per run and must never be hardcoded - the
        /// scan validates it, a literal would silently rot if SINTRAN lays out differently.
        /// </summary>
        public uint SwapFifoHeaderBase { get; private set; }

        /// <summary>
        /// take/fill/depth of the SWAP-WAIT fifo (X5SWH/X5SWF at +0x50/+0x52), for sampling
        /// THROUGH a stall rather than once.
        /// </summary>
        /// <remarks>
        /// The header address must come from the scan first. Sampling matters more than it
        /// looks: a one-shot read fires at the first call - i.e. during BOOT - and says nothing
        /// about the state during a later stall. That is the stage-boundary trap, and it caught
        /// this probe on its first outing (it reported depth=1 from early boot while the
        /// question was about the stall thousands of records later).
        ///
        /// Reads the SWAP-WAIT pair (0o50/0o51), NOT the message-communication fifo (0o3/0o4).
        /// Both share the X5MXF capacity cell, so capacity cannot tell them apart.
        /// </remarks>
        public string ReadSwapFifoState()
        {
            uint b = SwapFifoHeaderBase;
            if (b == 0) { return ""; }
            ushort mxf = host.ReadNd100Word(b + 0x0Au);
            ushort take = host.ReadNd100Word(b + 0x50u);
            ushort fill = host.ReadNd100Word(b + 0x52u);
            int depth = mxf == 0 ? -1 : (fill >= take ? fill - take : mxf - take + fill);
            return " | FIFO take=" + take + " fill=" + fill + " depth=" + depth + " cap=" + mxf;
        }

        /// <summary>
        /// ONE-SHOT: locate SINTRAN's X500DF global mailbox header by SCANNING the MPM window and
        /// validating each candidate, rather than deriving its address from a recipe.
        /// </summary>
        /// <remarks>
        /// WHY A SCAN. On the ND500 generation IServicerHost.MailboxHeaderBase returns 0
        /// (NDBusND500IF.cs) - our host does not expose the header because the ND500 servicer has
        /// no need of it. SINTRAN maintains it regardless: MP-P2-N500.NPL:131607 uses X500DF
        /// unconditionally. So the structure IS in the MPM and we simply do not know where.
        /// Two address recipes were proposed and one was withdrawn as wrong, so this does not guess:
        /// it tests every 2-byte-aligned candidate against constraints that a real header satisfies
        /// and random memory almost never does.
        ///
        /// LAYOUT (byte offsets from the header base; word offsets doubled):
        ///   X5MXF +0x0A  capacity   - 131637 "MX5PROCS; *AAX X5MXF-X5FIF; STATX" so it IS the
        ///                             capacity, not a pointer [V]
        ///   X5SWH +0x50  take  (Hente)
        ///   X5SWF +0x52  fill  (Fylle)   - consecutive with take, which is why 135761 loads both
        ///                                  as ONE double
        ///   X5SWB +0x54  fifo buffer address, stored as a CNVWADR DOUBLE (high halfword then low,
        ///                value is a WORD address, so x2 for bytes) - same encoding as HSWPI
        ///
        /// THE SELF-CHECK that makes a candidate falsifiable in one read: X5SWB must decode to an
        /// address INSIDE the MPM window. A wrong base decodes to garbage and is rejected.
        ///
        /// CAUTION - there are TWO fifos in this header and they must not be confused:
        ///   swap-wait fifo        X5SWH@0o50 X5SWF@0o51 X5SWB@0o52   &lt;- THIS one (the swapper stall)
        ///   message-comm fifo     X5HEN@0o3  X5FYL@0o4  X5FIF@0o6-7
        /// Both draw their capacity from the same X5MXF cell, so capacity alone cannot tell them
        /// apart. Note also X5MXF@5 lives in this GLOBAL header while X5ACT@5 lives in the PER-CPU
        /// extension block - same offset, different structures, no aliasing.
        /// </remarks>
        public string ScanForSwapFifoHeader(uint windowBytes = 0x20000u)
        {
            uint mpmBase = host.Nd500AddressBase;
            if (mpmBase == 0) { return " | FIFO-SCAN: no MPM base"; }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append(" | FIFO-SCAN base=0x").Append(mpmBase.ToString("X8")).Append(':');

            int hits = 0;
            for (uint off = 0; off + 0x58u < windowBytes && hits < 6; off += 2u)
            {
                uint b = mpmBase + off;

                // Capacity must be small and positive (MX5PROCS-ish). Rejects the vast majority.
                ushort mxf = host.ReadNd100Word(b + 0x0Au);
                if (mxf == 0 || mxf > 64) { continue; }

                // Take and fill must both be valid indices into a fifo of that capacity.
                ushort take = host.ReadNd100Word(b + 0x50u);
                ushort fill = host.ReadNd100Word(b + 0x52u);
                if (take >= mxf || fill >= mxf) { continue; }

                // THE SELF-CHECK: X5SWB is a CNVWADR double naming a WORD address; doubled it must
                // land inside the MPM window or this candidate is not a header at all.
                uint swb = (((uint)host.ReadNd100Word(b + 0x54u)) << 16) | host.ReadNd100Word(b + 0x56u);
                uint swbByte = swb * 2u;
                if (swbByte < mpmBase || swbByte >= mpmBase + windowBytes) { continue; }

                hits++;
                if (SwapFifoHeaderBase == 0) { SwapFifoHeaderBase = b; }
                sb.Append(" [+0x").Append(off.ToString("X5"))
                  .Append(" MXF=").Append(mxf)
                  .Append(" take=").Append(take)
                  .Append(" fill=").Append(fill)
                  .Append(" depth=").Append((fill >= take ? fill - take : mxf - take + fill))
                  .Append(" SWB=0x").Append(swbByte.ToString("X8")).Append(']');
            }
            if (hits == 0) { sb.Append(" NO CANDIDATE"); }
            return sb.ToString();
        }
    }
}
