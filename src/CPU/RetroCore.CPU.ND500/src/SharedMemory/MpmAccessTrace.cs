//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.CPU.ND500.SharedMemory
{
    // ============================================================================
    // MPM5 (5MPM / multiport-memory) access ring buffer.
    //
    // WHY: the ND-100 (SINTRAN) and the ND-500/5000 both reach the shared MPM
    // window. When we need insight into what is read/written there - e.g. whether
    // SINTRAN ever populates the swapper message block (MESSBUFF) at ND-100 byte
    // 0x420E30 - a small circular buffer of the most-recent accesses is far more
    // useful than a full multi-million-line boot log.
    //
    // TWO VANTAGE POINTS (each gets its own instance):
    //   1) RAW MPM view - hooked at TracingRam.Read/Write, the single backing-store
    //      choke point. Sees EVERY side (ND-100 Port A, ND-500 Port B, helpers);
    //      per-entry thread id separates the sources. No CPU context (byte only).
    //   2) ND-500/5000 CPU view - hooked in CpuND500's physical MPM path, where the
    //      CPU's split I/D space and PC ARE known. Each entry additionally carries
    //      the access WIDTH (1/2/4), the CPU PC, and the SPACE (Instruction vs Data)
    //      - context the RAM-level hook cannot see. This is "what the ND-500 CPU is
    //      doing in shared memory".
    //
    // SOURCE ATTRIBUTION (ND-100 vs ND-500) on the raw view is the calling managed
    // thread id: the two CPUs run on different threads, so the id separates them
    // with zero coordination and no racy shared "current source" flag.
    //
    // COST: disabled by default (Enabled == false) so normal runs pay only one bool
    // test per access. When enabled, an optional [FilterLo, FilterHi) byte window
    // plus CaptureReads/CaptureWrites toggles keep the ring focused. Capacity is
    // configurable per test via SetCapacity - some tests want far more than the
    // default 128 (e.g. to hold a whole place-domain descriptor build).
    // ============================================================================
    public sealed class MpmAccessTrace
    {
        // WHO PERFORMED AN ACCESS - the question `Nd100ExecutingPc` cannot answer.
        //
        // WriterUnattributed is NOT a synonym for "the ND-100 CPU". It means this trace could
        // not PROVE who did it. That distinction is the whole reason these constants exist:
        // treating an unproven write as a CPU store is exactly how 1064 descriptor writes were
        // attributed to a five-word wait loop containing no memory reference (2026-09-23).
        // Only the paths that mark themselves are named here; nothing is inferred.
        public const byte WriterUnattributed = 0;
        public const byte WriterNd500PortB = 1;   // CpuND500.Nd500PortBDepth > 0
        public const byte WriterDeviceDma = 2;    // NDBusDeviceBase.DeviceDmaDepth > 0
        public const byte WriterNd100Cpu = 3;     // CpuND100.Nd100CpuStoreDepth > 0
        public const byte WriterSharedMemHelper = 4;  // NDBusND500IF.SharedMemHelperDepth > 0
        public const byte WriterServicer = 5;     // NDBusND500IF.ServicerWriteDepth > 0
        public const byte WriterNd500Cpu = 6;     // CpuND500.Nd500CpuStoreDepth > 0

        /// <summary>Human-readable writer identity for a dump row.</summary>
        public static string WriterName(byte writer)
        {
            switch (writer)
            {
                case WriterNd500PortB: return "nd500-portB";
                case WriterDeviceDma: return "device-dma";
                case WriterNd100Cpu: return "nd100-cpu";
                case WriterSharedMemHelper: return "sharedmem-helper";
                case WriterServicer: return "servicer";
                case WriterNd500Cpu: return "nd500-cpu";
                default: return "unattributed";
            }
        }

        /// <summary>Which ND-500 address space an access came from.</summary>
        public const byte SpaceUnknown = 0;
        public const byte SpaceInstruction = 1; // I-space (program fetch)
        public const byte SpaceData = 2;        // D-space (load / store)

        /// <summary>One recorded MPM access.</summary>
        public struct Entry
        {
            public long Seq;        // monotonic sequence number of this recorded access

            // THE SHARED ND-500 EVENT SEQUENCE, so an MPM write can be ordered against a MON
            // call, a frame or a trap. Seq above counts only accesses THIS trace recorded and
            // therefore cannot be compared with anything outside it - which is precisely the
            // gap that blocked "was PST entry 13 written before or after the 3START?".
            public long EventSeq;
            public bool Write;      // true = write, false = read
            public uint ByteAddr;   // PHYSICAL ND-100 byte address (e.g. 0x00420E30)
            public uint Value;       // value (low Width bytes significant)
            public byte Width;       // access width in bytes: 1, 2 or 4
            public int ThreadId;    // calling managed thread id (source attribution)
            // WHAT THE ND-100 WAS EXECUTING at the access - NOT who performed it. The name is
            // long on purpose: this field was called `Pc`, and that short name is what made a
            // reader (me, 2026-09-23) treat it as the writer's identity. It is not. A DMA
            // transfer or another bus master lands in this same RAM and gets stamped with
            // whatever the ND-100 happened to be running, which is usually a wait loop.
            // 0 = not applicable (raw view, or an ND-500 Port B access).
            public uint Nd100ExecutingPc;
            public byte Space;       // SpaceUnknown / SpaceInstruction / SpaceData

            // OPTIONAL REGISTER SNAPSHOT at the access, packed two per word: X in the low half
            // of Xb and B in the high half, A in the low half of Al and L in the high half.
            // Both 0 when no register supplier is attached.
            //
            // WHY: Nd100ExecutingPc says what the ND-100 was RUNNING. It cannot say where a
            // written VALUE came from. On the ND-100 only B and X can be address registers, so
            // when the writer IS ND-100 code, its source pointer is in one of them.
            // 0 here means NOT CAPTURED, not "the register held zero" - see HasNd100Regs.
            public uint Nd100XB;
            public uint Nd100AL;

            /// <summary>The ND-500 P at the access - meaningful ONLY when Writer is
            /// WriterNd500Cpu, 0 otherwise. Names WHICH ND-500 instruction wrote the cell.</summary>
            public uint Nd500ExecutingP;

            /// <summary>Mnemonic of the ND-500 instruction at the access (null when unknown).</summary>
            public string Nd500Mnemonic;

            /// <summary>For a BIT instruction: which bit it wrote, and the value written.
            /// Only meaningful when Nd500Mnemonic is a bit instruction - the source statics are
            /// not cleared between instructions, so on any other row these are stale.</summary>
            public byte Nd500BitNo;
            public byte Nd500BitValue;

            /// <summary>Register PUTBI took the bit from (same staleness caveat).</summary>
            public byte Nd500BitReg;

            /// <summary>ND-500 I1-I4 at the access (0 when no supplier is attached).</summary>
            public uint Nd500I1, Nd500I2, Nd500I3, Nd500I4;

            /// <summary>WHO performed this access - see the Writer* constants. Defaults to
            /// WriterUnattributed, which means "not proven", never "the CPU did it".</summary>
            public byte Writer;

            /// <summary>True when a register supplier filled
            /// <see cref="Nd100XB"/>/<see cref="Nd100AL"/>. False means NOT CAPTURED - never
            /// "the registers were zero".</summary>
            public bool HasNd100Regs;
        }

        private Entry[] _ring;             // backing store, power-of-two length
        private int _mask;                 // _ring.Length - 1 (index wrap via AND)
        private readonly object _lock = new object();
        private long _total;               // total accesses RECORDED (post-filter), ever

        /// <summary>
        /// Master gate. False (default) = record nothing (one bool test per access).
        /// The harness flips this true just before the run it wants to observe.
        /// </summary>
        public volatile bool Enabled;

        /// <summary>
        /// Capture reads (default true). Turn OFF to keep the ring focused on writes
        /// only - useful to answer "does anyone ever WRITE this block?" without the
        /// far-more-frequent reads flushing the ring.
        /// </summary>
        public volatile bool CaptureReads = true;

        /// <summary>Capture writes (default true).</summary>
        public volatile bool CaptureWrites = true;

        /// <summary>
        /// Optional inclusive-low byte address of the capture window.
        /// Only honoured when <see cref="FilterHi"/> != 0.
        /// </summary>
        public uint FilterLo;

        /// <summary>
        /// Optional exclusive-high byte address of the capture window. 0 (default)
        /// = no window, record every enabled access. Set both to focus the ring on
        /// a structure of interest, e.g. the MESSBUFF around 0x00420E30.
        /// </summary>
        public uint FilterHi;

        /// <summary>
        /// SECOND, independent window - inclusive low byte address. Only honoured when
        /// <see cref="FilterHi2"/> != 0. An access is recorded if it falls in EITHER window.
        /// </summary>
        /// <remarks>
        /// WHY A SECOND WINDOW EXISTS. There is one ring per <c>TracingRam</c>, so two watches
        /// that both want it used to fight over it: the PST watch armed a window, then the L1
        /// watch re-pointed that same window AND called <see cref="Clear"/>, on the honest
        /// reasoning that two subjects in one dump under one heading is how a transcript comes
        /// to say something nobody measured. The cost was worse than the disease - the PST
        /// watch then printed NOTHING, and "no PST writes were seen" is indistinguishable from
        /// "the ring was emptied under it". MEASURED 2026-08-30: a capture with both armed
        /// showed an empty PSTWATCH, and I nearly published "SINTRAN never fills PST entry 14"
        /// off that silence.
        ///
        /// Two windows fix the real problem. Entries carry their address, so a dump can say
        /// which window each one belongs to - the subjects stay separable WITHOUT throwing away
        /// either one's evidence.
        /// </remarks>
        public uint FilterLo2;

        /// <summary>Exclusive high byte address of the second window; 0 disables it.</summary>
        public uint FilterHi2;

        /// <summary>A short label shown in the dump header (e.g. "raw-mpm" / "nd500-cpu").</summary>
        public string Label;

        /// <summary>
        /// Supplies a register snapshot to stamp on each recorded access: X/B packed into
        /// <paramref name="xb"/> (X low half, B high half) and A/L into <paramref name="al"/>
        /// (A low half, L high half).
        /// </summary>
        /// <remarks>
        /// A named delegate, not Func, per the house rules. It lives on the TRACE rather than on
        /// <see cref="TracingRam"/> - unlike the PC context supplier - so that accesses recorded
        /// by a direct <c>Record</c> call are stamped too, not only those arriving through the
        /// traced RAM. Out-parameters rather than a returned tuple keep it allocation-free on a
        /// path that runs per access.
        /// </remarks>
        public delegate void Nd100RegsSupplier(out uint xb, out uint al);

        /// <summary>
        /// Optional register stamper. Null (the default) leaves <c>Entry.HasRegs</c> false
        /// and both packed words 0 - the behaviour before this existed.
        ///
        /// WHY: the PC names WHO wrote a cell. For a block-copy loop that is not the question -
        /// the loop writes every byte of a record without deciding any of them, so the PC is the
        /// same for all of them and names nothing useful. The copy SOURCE is in an address
        /// register, and on the ND-100 only B and X can be address registers.
        /// </summary>
        public Nd100RegsSupplier Nd100RegsSource;

        /// <summary>Returns who is performing the current access - see the Writer* constants.</summary>
        /// <remarks>
        /// A named delegate, not Func, per the house rules. Null (default) records
        /// WriterUnattributed for every row, which is honest: with no supplier attached the
        /// trace genuinely does not know.
        /// </remarks>
        public delegate byte WriterIdSupplier();

        /// <summary>Optional writer identifier; null (default) leaves every row unattributed.</summary>
        public WriterIdSupplier WriterSource;

        /// <summary>Returns the ND-500 P at the current access (0 when not applicable).</summary>
        public delegate uint Nd500ExecutingPSupplier();

        /// <summary>Returns the ND-500 instruction mnemonic at the current access, or null.</summary>
        public delegate string Nd500MnemonicSupplier();

        /// <summary>Optional ND-500 mnemonic stamper; null (default) records nothing.</summary>
        public Nd500MnemonicSupplier Nd500MnemonicSource;

        /// <summary>Returns the bit number and value of the current BIT instruction.</summary>
        public delegate void Nd500BitSupplier(out byte bitNo, out byte bitValue, out byte bitReg);

        /// <summary>Optional bit stamper; null (default) records nothing.</summary>
        public Nd500BitSupplier Nd500BitSource;

        /// <summary>Returns ND-500 I1-I4 at the current access.</summary>
        public delegate void Nd500RegsSupplier(out uint i1, out uint i2, out uint i3, out uint i4);

        /// <summary>Optional ND-500 register stamper; null (default) records zeros.</summary>
        public Nd500RegsSupplier Nd500RegsSource;

        /// <summary>Optional ND-500 P stamper; null (default) records 0.</summary>
        public Nd500ExecutingPSupplier Nd500ExecutingPSource;

        /// <summary>
        /// Called at the instant a recorded WRITE lands on <see cref="TriggerAddr"/>.
        /// </summary>
        /// <remarks>
        /// WHY: some questions are about the machine's state AT a write, not after it. Reading
        /// ND-100 code at the end of a run answers "what is there now", and SINTRAN overlays
        /// code, so that is not the same as "what was there when this ran". This hook runs on
        /// the writing thread, inside the write, so a reader hung off it sees the memory the
        /// machine actually had. It is invoked OUTSIDE the ring lock.
        ///
        /// It fires on every matching write - the one-shot decision belongs to the handler,
        /// which is the only thing that knows whether it has what it came for.
        /// </remarks>
        public delegate void TraceWriteTrigger(uint byteAddr, uint value, uint nd100ExecutingPc, byte writer);

        /// <summary>Handler for <see cref="TriggerAddr"/>; null (default) disables the trigger.</summary>
        public TraceWriteTrigger OnTriggerWrite;

        /// <summary>
        /// Byte address that fires <see cref="OnTriggerWrite"/>. 0 (default) = never.
        /// </summary>
        public uint TriggerAddr;

        /// <param name="capacity">
        /// Requested ring size (kept small by default - "the last ~100"). Rounded UP
        /// to the next power of two so the slot index is a cheap AND, not a modulo.
        /// </param>
        /// <param name="label">Name of this trace in the text it prints.</param>
        public MpmAccessTrace(int capacity = 128, string? label = null)
        {
            Label = label;
            int cap = RoundUpPow2(capacity < 8 ? 8 : capacity);
            _ring = new Entry[cap];
            _mask = cap - 1;
        }

        /// <summary>Ring capacity (power of two, >= the requested size).</summary>
        public int Capacity => _ring.Length;

        /// <summary>Total accesses recorded so far (may exceed <see cref="Capacity"/>).</summary>
        public long TotalRecorded
        {
            get { lock (_lock) { return _total; } }
        }

        /// <summary>
        /// Resize the ring (per-test knob - some tests need far more than 128 to hold
        /// a whole build). Rounds up to a power of two and CLEARS existing entries.
        /// </summary>
        public void SetCapacity(int capacity)
        {
            int cap = RoundUpPow2(capacity < 8 ? 8 : capacity);
            lock (_lock)
            {
                _ring = new Entry[cap];
                _mask = cap - 1;
                _total = 0;
            }
        }

        /// <summary>
        /// Set (and enable) an address window in one call. lengthBytes covers the
        /// whole structure you want to watch (e.g. the MESSBUFF).
        /// </summary>
        public void EnableWindow(uint loByteAddr, uint lengthBytes)
        {
            FilterLo = loByteAddr;
            FilterHi = loByteAddr + lengthBytes;
            Enabled = true;
        }

        /// <summary>
        /// Arm a SECOND window ALONGSIDE the one <see cref="EnableWindow"/> set, instead of
        /// replacing it. Use this when a second watch wants the same ring - it keeps both
        /// subjects recorded, and neither watch's silence can then be an artefact of the other
        /// taking the ring away. Does NOT clear the ring, deliberately.
        /// </summary>
        public void AddWindow(uint loByteAddr, uint lengthBytes)
        {
            FilterLo2 = loByteAddr;
            FilterHi2 = loByteAddr + lengthBytes;
            if (FilterHi == 0)
            {
                // No first window armed: promote this to the first so the filter is honoured
                // at all (FilterHi == 0 means "no window", which admits everything).
                FilterLo = loByteAddr;
                FilterHi = loByteAddr + lengthBytes;
            }
            Enabled = true;
        }

        /// <summary>Turn capture off (keeps recorded entries).</summary>
        public void Disable()
        {
            Enabled = false;
        }

        /// <summary>
        /// Byte-granular record (raw RAM view - no CPU context). Delegates to the
        /// rich overload with width 1, no PC and unknown space.
        /// </summary>
        public void Record(bool write, uint byteAddr, byte value)
        {
            Record(write, byteAddr, value, 1, 0, SpaceUnknown);
        }

        /// <summary>
        /// Full record with CPU context. Callers gate on <see cref="Enabled"/> first
        /// so the disabled path never reaches here; the re-check keeps direct calls
        /// safe. Window + read/write filtering happen BEFORE the lock so filtered
        /// traffic is essentially free.
        /// </summary>
        public void Record(bool write, uint byteAddr, uint value, byte width, uint nd100ExecutingPc, byte space)
        {
            if (!Enabled)
                return;

            if (write ? !CaptureWrites : !CaptureReads)
                return;

            // EITHER window admits the access. Read both pairs into locals first: these are
            // plain fields written by the arming thread, and re-reading them inside the test
            // could see a half-updated pair.
            uint hi = FilterHi;
            if (hi != 0)
            {
                bool inFirst = byteAddr >= FilterLo && byteAddr < hi;
                uint hi2 = FilterHi2;
                bool inSecond = hi2 != 0 && byteAddr >= FilterLo2 && byteAddr < hi2;
                if (!inFirst && !inSecond)
                    return;
            }

            // SNAPSHOT THE REGISTERS OUTSIDE THE LOCK. The supplier only reads statics, and
            // holding the ring lock across a delegate call into another component is how a
            // diagnostic starts changing the timing of the thing it is measuring.
            WriterIdSupplier ws = WriterSource;
            byte writerId = ws == null ? WriterUnattributed : ws();
            Nd500ExecutingPSupplier ps = Nd500ExecutingPSource;
            uint nd500P = ps == null ? 0u : ps();
            Nd500MnemonicSupplier ms = Nd500MnemonicSource;
            string nd500Mn = ms == null ? null : ms();
            Nd500BitSupplier bs = Nd500BitSource;
            byte nd500BitNo = 0, nd500BitVal = 0, nd500BitReg = 0;
            if (bs != null) bs(out nd500BitNo, out nd500BitVal, out nd500BitReg);
            Nd500RegsSupplier n5rs = Nd500RegsSource;
            uint i1 = 0, i2 = 0, i3 = 0, i4 = 0;
            if (n5rs != null) n5rs(out i1, out i2, out i3, out i4);

            Nd100RegsSupplier rs = Nd100RegsSource;
            uint xb = 0, al = 0;
            bool hasRegs = false;
            if (rs != null)
            {
                rs(out xb, out al);
                hasRegs = true;
            }

            lock (_lock)
            {
                long seq = _total;
                _total = seq + 1;
                int slot = (int)(seq & _mask);
                _ring[slot].Seq = seq;
                _ring[slot].EventSeq = RetroCore.CPU.ND500.Nd500EventClock.Next();
                _ring[slot].Write = write;
                _ring[slot].ByteAddr = byteAddr;
                _ring[slot].Value = value;
                _ring[slot].Width = width;
                _ring[slot].ThreadId = Environment.CurrentManagedThreadId;
                _ring[slot].Nd100ExecutingPc = nd100ExecutingPc;
                _ring[slot].Space = space;
                _ring[slot].Nd100XB = xb;
                _ring[slot].Nd100AL = al;
                _ring[slot].HasNd100Regs = hasRegs;
                _ring[slot].Writer = writerId;
                _ring[slot].Nd500ExecutingP = nd500P;
                _ring[slot].Nd500Mnemonic = nd500Mn;
                _ring[slot].Nd500BitNo = nd500BitNo;
                _ring[slot].Nd500BitValue = nd500BitVal;
                _ring[slot].Nd500BitReg = nd500BitReg;
                _ring[slot].Nd500I1 = i1; _ring[slot].Nd500I2 = i2;
                _ring[slot].Nd500I3 = i3; _ring[slot].Nd500I4 = i4;
            }

            // OUTSIDE the lock, and last: the handler may read guest memory, which must not
            // happen with the ring lock held.
            if (write && byteAddr == TriggerAddr && TriggerAddr != 0)
            {
                TraceWriteTrigger t = OnTriggerWrite;
                if (t != null)
                    t(byteAddr, value, nd100ExecutingPc, writerId);
            }
        }

        /// <summary>
        /// Snapshot the ring in CHRONOLOGICAL order (oldest first). Returns at most
        /// <see cref="Capacity"/> entries - the most recent ones when the ring has wrapped.
        /// </summary>
        public Entry[] Snapshot()
        {
            lock (_lock)
            {
                int cap = _ring.Length;
                long totalL = _total;
                int n = totalL < cap ? (int)totalL : cap;
                Entry[] result = new Entry[n];
                long start = totalL - n; // seq of the oldest still-live entry
                for (int i = 0; i < n; i++)
                    result[i] = _ring[(int)((start + i) & _mask)];
                return result;
            }
        }

        /// <summary>Clear all recorded entries and reset the sequence counter.</summary>
        public void Clear()
        {
            lock (_lock)
            {
                _total = 0;
                for (int i = 0; i < _ring.Length; i++)
                    _ring[i] = default;
            }
        }

        /// <summary>
        /// Human-readable dump, oldest first. maxLines &gt; 0 trims to the last maxLines
        /// entries. Per line: "#seq [T{tid}] {I|D}? {R|W}{w} @0xADDR = 0xVAL  nd100was=0xPC?".
/// `nd100was` is WHAT THE ND-100 WAS EXECUTING, not who performed the access.
        /// </summary>
        public string Dump(int maxLines = 0)
        {
            Entry[] entries = Snapshot();
            long total;
            int cap;
            lock (_lock) { total = _total; cap = _ring.Length; }

            StringBuilder sb = new StringBuilder();
            sb.Append("MPM access trace");
            if (!string.IsNullOrEmpty(Label))
            {
                sb.Append(" '");
                sb.Append(Label);
                sb.Append('\'');
            }
            sb.Append(": ");
            sb.Append(entries.Length);
            sb.Append(" shown of ");
            sb.Append(total);
            sb.Append(" recorded (cap ");
            sb.Append(cap);
            sb.Append(')');
            if (FilterHi != 0)
            {
                sb.Append(" [window 0x");
                sb.Append(FilterLo.ToString("X6"));
                sb.Append("..0x");
                sb.Append(FilterHi.ToString("X6"));
                sb.Append(")");
            }
            sb.Append('\n');

            // Say what a MISSING pc means, in the dump itself. The stamper records the ND-100
            // context, so an ND-500 Port B access to this same RAM deliberately carries none -
            // otherwise it would show the parked ND-100 wait loop and read as a real culprit.
            sb.Append("  (by = WHO performed the access, where it could be PROVEN. `unattributed` means\n"
                + "   this trace could not prove it - it does NOT mean the ND-100 CPU did it.\n");
            sb.Append("  (nd100was = what the ND-100 was EXECUTING at the access, NOT who performed it.\n"
                + "   A DMA transfer or another bus master reaches this same RAM and is stamped with\n"
                + "   whatever the ND-100 happened to be running, which is usually a wait loop - so a\n"
                + "   repeated nd100was is NOT evidence that that code did the writing. A row with NO\n"
                + "   nd100was did not come from the ND-100 side at all: typically an ND-500 Port B access.)");
            sb.Append((char)10);

            // ...AND HOW MANY OF THOSE THIS CAPTURE ACTUALLY HOLDS.
            //
            // The legend above describes a row type. A legend is not a measurement, and on
            // 2026-09-21 that difference produced a published, wrong conclusion: a watch on a
            // shared-RAM byte showed every row carrying a pc=, and the legend was cited as
            // proof that "the ND-500 does not write it either". Presence-testing afterwards
            // found ZERO pc-less rows in EVERY capture from those runs, including a
            // 165328-entry window - so the trace never carried an ND-500 access at all and the
            // absence meant nothing.
            //
            // Printing the count makes that unmissable: "Port B rows: 0 of N" says the channel
            // is empty, where the legend alone quietly implies it is live.
            int noPc = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].Nd100ExecutingPc == 0)
                {
                    noPc++;
                }
            }
            sb.Append("  Port B rows (no nd100was=): ");
            sb.Append(noPc);
            sb.Append(" of ");
            sb.Append(entries.Length);
            if (noPc == 0)
            {
                sb.Append("  *** NONE - this capture carries NO ND-500-side access, so absence "
                    + "here is evidence about the TRACE, not about the ND-500 ***");
            }
            sb.Append((char)10);

            int startIdx = 0;
            if (maxLines > 0 && entries.Length > maxLines)
                startIdx = entries.Length - maxLines;

            for (int i = startIdx; i < entries.Length; i++)
            {
                Entry e = entries[i];
                sb.Append("  #");
                sb.Append(e.Seq);
                sb.Append(" [");
                sb.Append(e.EventSeq);          // shared sequence - orders against the other trails
                sb.Append(']');
                sb.Append(" [T");
                sb.Append(e.ThreadId);
                sb.Append(']');
                if (e.Space == SpaceInstruction) sb.Append(" I");
                else if (e.Space == SpaceData) sb.Append(" D");
                sb.Append(' ');
                sb.Append(e.Write ? "W" : "R");
                sb.Append(e.Width); // 1/2/4
                sb.Append(" @0x");
                sb.Append(e.ByteAddr.ToString("X6"));
                sb.Append(" = 0x");
                sb.Append(e.Value.ToString("X" + (e.Width * 2).ToString()));
                // WHO DID IT comes FIRST, before what the ND-100 happened to be running, because
                // that is the field a reader actually wants and the one that was missing.
                sb.Append("  by=").Append(WriterName(e.Writer));
                if (e.Writer == WriterNd500Cpu && e.Nd500ExecutingP != 0)
                {
                    sb.Append(" nd500P=0x").Append(e.Nd500ExecutingP.ToString("X8"));
                    if (!string.IsNullOrEmpty(e.Nd500Mnemonic))
                    {
                        sb.Append(' ').Append(e.Nd500Mnemonic);
                        // Only for the instructions the bit fields actually describe - printing
                        // them on any other row would show a stale bit as if it were this store's.
                        if (e.Nd500Mnemonic == "putbi" || e.Nd500Mnemonic == "clebi"
                            || e.Nd500Mnemonic == "setbi")
                        {
                            sb.Append(" bit").Append(e.Nd500BitNo)
                              .Append(":=").Append(e.Nd500BitValue);
                            if (e.Nd500Mnemonic == "putbi")
                            {
                                sb.Append("(from I").Append(e.Nd500BitReg).Append(')');
                                sb.Append(" I1=").Append(e.Nd500I1)
                                  .Append(" I2=").Append(e.Nd500I2)
                                  .Append(" I3=").Append(e.Nd500I3)
                                  .Append(" I4=").Append(e.Nd500I4);
                            }
                        }
                    }
                }
                if (e.Nd100ExecutingPc != 0)
                {
                    sb.Append("  nd100was=0x");
                    sb.Append(e.Nd100ExecutingPc.ToString("X8"));
                }
                // REGISTERS IN OCTAL, because every SINTRAN address we compare them against is
                // octal (ENT0 is 0o11302, not 0x12C2) and converting by hand at the desk is how
                // an off-by-a-radix reading happens. A is data, so it stays hex.
                // Only printed when a supplier actually filled them - a row with no X=/B= means
                // NOT CAPTURED, never "the registers were zero".
                if (e.HasNd100Regs && (e.Nd100XB != 0 || e.Nd100AL != 0))
                {
                    sb.Append("  X=0o");
                    sb.Append(Convert.ToString(e.Nd100XB & 0xFFFF, 8));
                    sb.Append(" B=0o");
                    sb.Append(Convert.ToString((e.Nd100XB >> 16) & 0xFFFF, 8));
                    sb.Append(" A=0x");
                    sb.Append((e.Nd100AL & 0xFFFF).ToString("X4"));
                    sb.Append(" L=0o");
                    sb.Append(Convert.ToString((e.Nd100AL >> 16) & 0xFFFF, 8));
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // Next power of two >= v (v >= 1).
        private static int RoundUpPow2(int v)
        {
            v--;
            v |= v >> 1;
            v |= v >> 2;
            v |= v >> 4;
            v |= v >> 8;
            v |= v >> 16;
            return v + 1;
        }
    }

    // ============================================================================
    // A RAM that additionally records each byte access into an MpmAccessTrace.
    //
    // This is the RAW-view choke point for MPM5 insight: because the ND-100 memory
    // bank, the ND-500 Port B path, and the harness helpers all read/write the SAME
    // backing RAM object, overriding the virtual Read/Write here captures EVERY side.
    // When the trace is disabled the overhead is one null/bool test.
    // ============================================================================
    public sealed class TracingRam : WriteWatchRam
    {
        private readonly MpmAccessTrace _trace;

        public TracingRam(uint startAddress, uint length, string name, MpmAccessTrace trace)
            : base(startAddress, length, name)
        {
            _trace = trace;
        }

        /// <summary>
        /// Supplies the caller context to stamp on each recorded access. Returns whatever
        /// identifies the writer on this machine - typically the driving CPU's program counter,
        /// optionally with its interrupt level packed into the high half.
        /// </summary>
        /// <remarks>
        /// A named delegate, not Func, per the house rules; a FIELD, not a property, because it
        /// is read on every traced access.
        /// </remarks>
        public delegate uint Nd100ExecutingPcSupplier();

        /// <summary>
        /// Optional context stamper. Null (the default) records 0, which the dump renders as
        /// "no pc" - the behaviour before this existed.
        ///
        /// WHY: the trace already carries a managed thread id, and a thread id can prove that
        /// TWO writers exist but can never NAME either of them. A window over one page frame
        /// showed all 2048 bytes rewritten by a thread that was not the CPU thread, and nothing
        /// in the recorded data could say what it was - the disc controller was the obvious
        /// guess and spins no thread, so the guess was unsupported. A PC turns that into an
        /// instruction address.
        /// </summary>
        public Nd100ExecutingPcSupplier Nd100ExecutingPcSource;

        /// <summary>The attached access trace (never null once constructed).</summary>
        public MpmAccessTrace Trace => _trace;

        public override byte Read(uint address)
        {
            // base.Read applies address filtering + any data-bits mask; record the
            // value the caller actually observes (the CPU's real view).
            byte v = base.Read(address);
            MpmAccessTrace t = _trace;
            if (t != null && t.Enabled)
            {
                // Only ask for context when the trace is ON, so an armed-but-disabled trace
                // costs a null check and nothing else on this hot path.
                Nd100ExecutingPcSupplier c = Nd100ExecutingPcSource;
                t.Record(false, address, v, 1, c == null ? 0u : c(), MpmAccessTrace.SpaceUnknown);
            }
            return v;
        }

        public override void Write(uint address, byte value)
        {
            base.Write(address, value);
            MpmAccessTrace t = _trace;
            if (t != null && t.Enabled)
            {
                Nd100ExecutingPcSupplier c = Nd100ExecutingPcSource;
                t.Record(true, address, value, 1, c == null ? 0u : c(), MpmAccessTrace.SpaceUnknown);
            }
        }

        /// <summary>A test-and-set store: recorded as the write it is.</summary>
        public override byte Exchange(uint address, byte value)
        {
            byte old = base.Exchange(address, value);
            MpmAccessTrace t = _trace;
            if (t != null && t.Enabled)
            {
                Nd100ExecutingPcSupplier c = Nd100ExecutingPcSource;
                t.Record(true, address, value, 1, c == null ? 0u : c(), MpmAccessTrace.SpaceUnknown);
            }
            return old;
        }
    }
}
