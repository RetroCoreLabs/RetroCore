//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Accp.Devices
{
    /// <summary>
    /// Where a control-store microword ends up. An interface rather than a direct reference to
    /// the ND-5000's <c>ControlStore</c> on purpose: the ACCP is a separate NuGet package, and
    /// making it depend on the ND-5000 CPU package would force every ACCP consumer to pull the
    /// CPU in. The wiring layer supplies a two-line adapter instead.
    /// <para>
    /// It also means this link can be tested at unit speed with no ND-5000 present, which
    /// matters when the alternative is a 20-minute firmware boot.
    /// </para>
    /// </summary>
    public interface IControlStoreSink
    {
        /// <summary>
        /// Number of addressable microwords. The ND-5000 control store has 16384, and the
        /// firmware's address parameter arrives as <c>parameter + 0x3FF0</c> - a space of about
        /// 0x4000 units, which is the independent corroboration that the two agree.
        /// </summary>
        int WordCount { get; }

        /// <summary>Writes one 128-bit microword.</summary>
        /// <param name="address">Control-store word address.</param>
        /// <param name="hi">The most significant 64 bits.</param>
        /// <param name="lo">The least significant 64 bits.</param>
        void WriteWord(int address, ulong hi, ulong lo);

        /// <summary>
        /// Reads one 128-bit microword back.
        /// <para>
        /// The firmware read-back-verifies every control-store access (<c>0x775A</c> issues
        /// <c>0x2010</c> then shifts the word in through <c>0x77B6</c>), and its "Control Store
        /// sample test" reads a word at a stated ADDRESS. Serving that from the staging buffer
        /// returns whatever was written most recently instead of what lives at the address, which
        /// is how that test came to report `5640 51AF...` where it expected `7698 B027...`.
        /// </para>
        /// </summary>
        /// <param name="address">Control-store word address.</param>
        /// <param name="hi">The most significant 64 bits.</param>
        /// <param name="lo">The least significant 64 bits.</param>
        /// <returns><see langword="true"/> when the address holds a word that was written.</returns>
        bool TryReadWord(int address, out ulong hi, out ulong lo);

        /// <summary>
        /// Asks the ND-5000 side to start its microengine at <paramref name="address"/>.
        /// </summary>
        /// <param name="address">Control-store word address latched by the address phase.</param>
        /// <returns>
        /// <see langword="true"/> when something actually started a microengine. The default
        /// returns <see langword="false"/>.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Issued when the firmware writes <see cref="Nd5000ControlStoreLink.CommandMicroprogramArm"/>
        /// (<c>0x0017</c>) - see ROM <c>0x78CA</c>, the worker behind the card's START.
        /// </para>
        /// <para>
        /// <b>It has a default implementation on purpose</b>, for two reasons. A sink that only
        /// stores microwords is a legitimate thing to be, and every existing implementation should
        /// keep compiling without being touched - one of them belongs to another agent.
        /// </para>
        /// <para>
        /// <b>And returning false is the honest answer, not a stub.</b> The card's start/stop test
        /// passes only when word[6] of its read-back buffer reads <c>0x0100</c>, so a sink that
        /// claimed to have started something without executing microcode would convert a real
        /// failure into a fabricated pass - the same mistake as holding <c>0x660000</c> bit 0 high
        /// for a card that is not there.
        /// </para>
        /// </remarks>
        bool StartMicroprogram(int address) => false;
    }

    /// <summary>
    /// The ACCP's ND-5000-facing control-store interface: the thing that makes
    /// <c>LOAD-CONTROL-STORE</c> actually reach an ND-5000 instead of a stub.
    /// <para>
    /// Until this existed, every window the firmware uses to talk to the ND-5000 was an
    /// <see cref="AccpLoggingStub"/> returning a canned byte, and <c>0x660000</c> bit 0
    /// ("control-store operation OK") was deliberately held LOW so the card would report
    /// "no ND-5000 present" rather than fabricate a pass. This class earns that bit.
    /// </para>
    ///
    /// <para><b>The protocol, carved from the firmware</b>
    /// (NDInsight <c>SINTRAN/ND5000/ACCP-COMPLETE-REFERENCE.md</c> sections 2.4l / 2.4m / 2.4n,
    /// routines <c>0x741E</c>, <c>0x76E6</c>, <c>0x7776</c>, <c>0x77B6</c>, <c>0x775A</c>):</para>
    /// <code>
    ///   0x220000   clock / command port. BOTH a parallel command register AND the clock
    ///              line inside a shift sequence - which one it is depends on phase.
    ///   0x330000   control latch. Bit 2 OR bit 1 gates a control-store operation (set
    ///              before, cleared after) - there are two parallel paths, 0x741E uses
    ///              bit 2 and 0x764E uses bit 1. See GateBitAlternate.
    ///   0x440000   ND-5000 data pair, LOW half.
    ///   0x550000   ND-5000 data pair, HIGH half - the microword staging port.
    ///   0x660000   status. Bit 0 = "control-store operation OK".
    /// </code>
    ///
    /// <para><b>The command port is the ACON decoder</b> - ND-05.020.01 page 113, table 9. Bits
    /// 4..0 are a command code, bits 15..12 are AEDRL / EAOB / MODE / ASDI, and bits 11..5 are
    /// unused. Every one of the 23 distinct literals the firmware writes to <c>0x220000</c> fits
    /// that, with bits 11..5 zero in all of them - see <c>AconDecoderTableTests</c>. The codes
    /// that matter here:</para>
    /// <code>
    ///   0x06  WCS      write control store        == the write commit
    ///   0x15  ARMA     ACCP reclock MAR           == the address latch
    ///   0x18  AMIRCK   reclock MIR from the word  == the READ strobe
    ///   0x10  MDCLK    clock the MISR             0x0F  ADCLK  clock the ASR
    ///   0x11  CAPR     parallel-capture into APR  (read direction only)
    /// </code>
    ///
    /// <para><b>WRITE one microword - ROM 0x73B2, 24 callers. There is no gate in it.</b></para>
    /// <code>
    ///   0x76E6   address phase: address -> 0x550000, 16 clock pairs, 0x3010, ARMA, 0x0010
    ///   0x7776   shift OUT: for each of 8 words - word -> 0x550000, then 8x [MDCLK, ADCLK]
    ///   0x3010 / 0x0006 / 0x0010                  WCS, bracketed
    /// </code>
    ///
    /// <para><b>READ one microword - ROM 0x741E, 17 callers. This is the one with the gate.</b></para>
    /// <code>
    ///   0x76E6   address phase, as above
    ///   0x330000 bit 2 := 1                       gate on
    ///   0x220000 := 0x0018                        AMIRCK - load MIR FROM the addressed word
    ///   test 0x660000 bit 0                       success?
    ///   0x330000 bit 2 := 0                       gate off
    ///   0x775A   0x220000 := 0x2010, then 0x77B6 shifts the 8 words IN
    /// </code>
    ///
    /// <para>
    /// <b>The gate and 0x0018 belong to the READ.</b> This class used to weld them onto a write
    /// and commit on <c>0x0018</c>, which meant every read of the store also wrote it. The caller
    /// at ROM <c>0x8CE0</c> settles the direction: it writes through <c>0x73B2</c>, reads through
    /// <c>0x741E</c>, and COMPARES the eight words that came back against its own source.
    /// </para>
    ///
    /// <para>
    /// Shift direction is distinguished by the phase order of the clock pair - MDCLK then ADCLK is
    /// a write, ADCLK then MDCLK is a read - and the read additionally issues <c>0x2011</c>
    /// (MODE+CAPR) before reading each word back off <c>0x550000</c>. Note the two clocks drive
    /// DIFFERENT shift registers (MISR and ASR); they are not two phases of one clock.
    /// </para>
    ///
    /// <para><b>MODELLING ASSUMPTION, stated rather than hidden.</b> The 128-bit microword is
    /// taken from the EIGHT 16-bit words written to <c>0x550000</c> before the WCS command, in the
    /// order written. The clock pairs are counted and checked for phase order but are not modelled
    /// bit by bit: the firmware emits 8 clock pairs per 16-bit word, which is not one clock per
    /// bit, so the exact serial mechanism is NOT proven and is deliberately NOT invented here. If
    /// a future carve settles it, only <see cref="OnClockPair"/> and the staging buffer need to
    /// change.</para>
    ///
    /// <para>
    /// The ND-5000 side is <see cref="IControlStoreSink.WriteWord"/>. One note on the firmware's
    /// <c>parameter + 0x3FF0</c>: it was read here as "a space of about 0x4000 units", offered as
    /// corroboration. It is not a space size - <c>0x3FF0..0x3FF4</c> are the top five words of the
    /// 16384-word store, the scratch microwords that ROM <c>0x74A6</c> saves and <c>0x756C</c>
    /// restores around a patch. The conclusion was right; that reason for it was not.
    /// </para>
    /// </summary>
    [Chip(0,
        Name = "ND-5000 link",
        Description = "What the ACCP has set on the signals to the ND-5000: command, mode, data pair, address and microinstruction register",
        Manufacturer = "Norsk Data",
        PartNumber = "ND-324716")]
    [ChipIndirectRegisterMap(typeof(Nd5000LinkRegister), RegisterWidthBytes = 2)]
    public sealed class Nd5000ControlStoreLink : IAccpStatusBitSource, IIndirectRegisterFile
    {
        /// <summary>
        /// The bits this link contributes to the status word at <c>0x660000</c> - bit 0,
        /// "control-store operation OK". Earned, never stubbed: see <see cref="Status"/>.
        /// </summary>
        public byte HighBits => _status;

        /// <summary>Command word that performs the staged control-store operation (0x741E:7446).</summary>
        public const ushort CommandReadReclockMir = 0x0018;

        /// <summary>Command word issued by 0x775A before a read-back verify.</summary>
        public const ushort CommandVerify = 0x2010;

        /// <summary>Command word issued per word during shift-in (0x77B6).</summary>
        public const ushort CommandShiftInWord = 0x2011;

        /// <summary>Command word for the operation issued at 0x774C.</summary>
        public const ushort CommandOperation = 0x2018;

        /// <summary>
        /// First of the two words the start-microprogram sequence writes (ROM <c>0x78FC</c>).
        /// </summary>
        /// <remarks>
        /// Carved from <c>0x78CA</c>, the worker behind START (<c>0x7A66</c>). The sequence is an
        /// address phase, then a gate open, then <c>0x0017</c> immediately followed by
        /// <c>0x0015</c>, then the gate closes. STOP (<c>0x7A84</c> -&gt; <c>0x795A</c>) issues no
        /// command word at all - it only manipulates the <c>0x330001</c> latch.
        /// </remarks>
        public const ushort CommandMicroprogramArm = 0x0017;

        /// <summary>
        /// The command that ends the ADDRESS PHASE at ROM <c>0x7714</c>: it latches the word most
        /// recently written to <c>0x550000</c> as the control-store address.
        /// </summary>
        /// <remarks>
        /// This replaces the "address is the NINTH GATED word" model, which was an artifact of the
        /// two latch bytes being folded together. The real address phase (<c>0x76E6</c>, called by
        /// EVERY path before the gate opens) is:
        /// <code>
        /// 7704  move.w (0x14,A6),(0x00550000).l   ; the address, written ONCE
        /// 770c  move.w D4,(A0) / move.w D5,(A0)   ; 16 clock pairs
        /// 7714  move.w #0x3010,(A0)               ; THIS - latch it as the address
        /// </code>
        /// Because it is an explicit command, the address no longer depends on the gate being open
        /// at the right moment.
        /// </remarks>
        public const ushort CommandModeAsdiClock = 0x3010;

        /// <summary>
        /// ACON command <c>6h</c>: WCS, "write control store". The real control-store write commit.
        /// </summary>
        /// <remarks>
        /// ND-05.020.01 page 113, table 9. Issued at exactly two ROM sites, <c>0x73D2</c> and
        /// <c>0x7408</c>, and the only write-control-store strobe in the whole firmware. The live
        /// one is <c>0x73B2</c>, which shifts eight words out through <c>0x7776</c> first;
        /// <c>0x73EE</c> is a near-twin with no shift and no callers at all.
        /// </remarks>
        public const ushort CommandWriteControlStore = 0x0006;

        /// <summary>
        /// ACON command <c>15h</c>: ARMA, "ACCP reclock MAR". Latches the control-store address.
        /// </summary>
        /// <remarks>
        /// ROM <c>0x7728</c>, the end of the address phase at <c>0x76E6</c>. This was previously
        /// called <c>CommandStrobe</c> and dismissed as "a generic strobe issued by every
        /// control-store access", which is true and was the reason it looked uninformative. It is
        /// the address latch: it is issued ONCE per access, inside the address phase, whereas the
        /// <c>0x3010</c> that used to carry that role is issued twice on a write.
        /// </remarks>
        public const ushort CommandReclockMar = 0x0015;


        /// <summary>First half of the clock pair. Write phase emits this FIRST.</summary>
        public const ushort ClockA = 0x0010;

        /// <summary>Second half of the clock pair. Read phase emits this FIRST.</summary>
        public const ushort ClockB = 0x000F;

        /// <summary>
        /// Bit 2 of the 0x330000 latch - the gate used by the <c>0x741E</c> path, which is the
        /// one behind the <c>LOAD-CONTROL-STORE</c> console command.
        /// </summary>
        public const byte GateBit = 1 << 2;

        /// <summary>
        /// Bit 1 of the 0x330000 latch - the gate used by the <c>0x764E</c> path.
        /// <para>
        /// MEASURED 2026-08-04. There are TWO parallel control-store paths (reference section
        /// 2.4m): <c>0x741E</c> and <c>0x764E</c> are near-twins - same <c>0x0018</c> command,
        /// same <c>0x660000</c> bit 0 success test, same error latch - differing only in which
        /// gate bit they use and which status word they read. The two bits select which buffered
        /// CI-bit group the operation acts on.
        /// </para>
        /// <para>
        /// Recognising only bit 2 was a real defect, and the firmware found it: booting the card
        /// with an ND-5000 attached printed "Loading control store with selftests..." and drove
        /// 1,636,661 clock pairs, yet delivered ZERO microwords - because the gate never opened,
        /// so every staged word was consumed as an address instead.
        /// </para>
        /// </summary>
        public const byte GateBitAlternate = 1 << 1;

        /// <summary>Either gate bit opens a control-store operation.</summary>
        public const byte GateMask = GateBit | GateBitAlternate;

        /// <summary>Bit 0 of 0x660000 - "control-store operation OK".</summary>
        public const byte StatusOperationOkBit = 1 << 0;

        /// <summary>Number of 16-bit words in one ND-5000 microword (128 bits).</summary>
        public const int WordsPerMicroword = 8;

        private readonly IControlStoreSink _controlStore;

        /// <summary>The 8 words staged for (or read back from) the control store.</summary>
        private readonly ushort[] _staging = new ushort[WordsPerMicroword];

        /// <summary>
        /// The latched copy of a completed microword, held until a perform command consumes it.
        /// See the note where it is filled: the gate closes and reopens between the shift and
        /// the perform, so the live staging buffer is gone by then.
        /// </summary>
        private readonly ushort[] _pending = new ushort[WordsPerMicroword];

        /// <summary>Control-store address latched alongside <see cref="_pending"/>.</summary>
        private int _pendingAddress;

        /// <summary>True when <see cref="_pending"/> holds a microword awaiting a perform.</summary>
        private bool _pendingReady;

        /// <summary>How many words have been written to 0x550000 in the current phase.</summary>
        private int _stagedCount;

        /// <summary>Latched control-store address, from the address phase (0x76E6).</summary>
        private int _address;

        /// <summary>True between gate-on and gate-off (0x330000 bit 2).</summary>
        private bool _gated;

        /// <summary>Last value written to 0x220000, so a clock PAIR can be recognised.</summary>
        private ushort _lastClock;

        /// <summary>The 0x330000 latch as the firmware last wrote it.</summary>
        private byte _latch;

        /// <summary>The 0x330001 latch byte - a SEPARATE register, held but not interpreted.</summary>
        private byte _latchHigh;

        // The last command word, for the register list.
        private ushort _lastCommand;

        /// <summary>The 0x660000 status byte this link drives.</summary>
        private byte _status;

        /// <summary>
        /// High half of the 32-bit data pair, as last written to <c>0x550000</c>.
        /// <para>
        /// <c>0x71F8</c> is a 32-bit round trip: low half to <c>0x440000</c>, high half to
        /// <c>0x550000</c>, some commands, then both read back. The card's BUS test does exactly
        /// this and expects its value returned unchanged - it wrote <c>1C58</c> / <c>7698</c> and
        /// expects <c>1C587698</c>. An absent ND-5000 returns nothing, which is why that test
        /// read <c>00000000H</c> before the pair was modelled.
        /// </para>
        /// </summary>
        private ushort _dataPairHigh;

        /// <summary>Low half of the 32-bit data pair, as last written to <c>0x440000</c>.</summary>
        private ushort _dataPairLow;

        /// <summary>
        /// True while a control-store read-back is in progress, i.e. between the <c>0x2010</c>
        /// verify command and the next data WRITE. It decides what a read of <c>0x550000</c>
        /// means: the microword being shifted back in, or the high half of the 32-bit pair.
        /// </summary>
        private bool _readbackActive;

        /// <summary>Word index for read-back, walked by the 0x2011 command.</summary>
        private int _readbackIndex;

        /// <summary>True once a microword has been committed - read-back returns it.</summary>
        private bool _haveReadback;

        /// <summary>
        /// The last 8 words written to <c>0x550000</c> OUTSIDE the gate, oldest first - the
        /// microword <c>0x7776</c> shifts out ahead of a <see cref="CommandOperation"/>.
        /// <para>
        /// A ring rather than a counted buffer on purpose: ungated writes to this port serve TWO
        /// jobs (the 32-bit data pair and this shift-out), and nothing in the protocol announces
        /// which is starting. Keeping the most recent eight makes "the word just shifted out" well
        /// defined however many stray pair writes preceded it, with no flag to get wrong.
        /// </para>
        /// </summary>
        /// <summary>
        /// Slots in the shift ring: one MORE than a microword.
        /// </summary>
        /// <remarks>
        /// The extra slot exists because the ADDRESS PHASE writes through the same 0x550000 port,
        /// immediately after the eight microword halves. With only eight slots that ninth write
        /// evicted the first half before anything could tell it was an address, and the microword
        /// committed one word out of step (measured: <c>33445566...F0010100</c> stored where
        /// <c>11223344...DDEEF001</c> was expected). Nine slots keep all of it, and
        /// <see cref="CommandReclockMar"/> then decides which eight to use.
        /// </remarks>
        private const int RingSlots = WordsPerMicroword + 1;

        private readonly ushort[] _mirShift = new ushort[RingSlots];

        /// <summary>Write cursor into <see cref="_mirShift"/>.</summary>
        private int _mirShiftIndex;

        /// <summary>How many words have entered <see cref="_mirShift"/>, capped at <see cref="RingSlots"/>.</summary>
        private int _mirShiftCount;

        /// <summary>
        /// True when the newest ring entry is a control-store ADDRESS rather than a microword
        /// half, i.e. an address phase has just latched one. Cleared by the next ungated shift.
        /// </summary>
        private bool _addressIsNewestInRing;

        /// <summary>
        /// Copies the eight microword halves out of the shift ring, oldest first.
        /// </summary>
        /// <param name="skipNewest">Newest entries to ignore - 1 when an address sits on top.</param>
        /// <param name="destination">Receives <see cref="WordsPerMicroword"/> words.</param>
        /// <returns><see langword="false"/> when the ring does not hold that many words.</returns>
        /// <remarks>
        /// One place computes ring indices, because doing it inline three times is how the words
        /// ended up one position out of step in the first place.
        /// </remarks>
        private bool TryCopyRing(int skipNewest, ushort[] destination)
        {
            if (_mirShiftCount < WordsPerMicroword + skipNewest) { return false; }

            // The newest entry sits just behind the write cursor, so walk back far enough to
            // cover the eight wanted words plus anything being skipped.
            int start = ((_mirShiftIndex - skipNewest - WordsPerMicroword) % RingSlots + RingSlots) % RingSlots;
            for (int i = 0; i < WordsPerMicroword; i++)
            {
                destination[i] = _mirShift[(start + i) % RingSlots];
            }
            return true;
        }

        /// <summary>
        /// True when the most recent operation loaded the MIR, so a read-back must serve the MIR
        /// rather than the control store. The firmware uses the SAME verify sequence for both.
        /// </summary>
        private bool _readbackFromMir;

        /// <summary>High 64 bits of the microinstruction register, most significant first.</summary>
        public ulong MirHi { get; private set; }

        /// <summary>Low 64 bits of the microinstruction register.</summary>
        public ulong MirLo { get; private set; }

        /// <summary>True once <see cref="CommandOperation"/> has loaded the MIR at least once.</summary>
        public bool MirLoaded { get; private set; }

        /// <summary>
        /// Number of <see cref="CommandOperation"/> (0x2018) operations that loaded the MIR.
        /// <para>
        /// Kept separate from <see cref="MicrowordsWritten"/> because conflating the two produced
        /// a wrong claim once: a boot showing "281 microwords written" was really 281 MIR loads
        /// and no addressed control-store write at all.
        /// </para>
        /// </summary>
        public int MirLoads { get; private set; }

        /// <summary>Number of microwords successfully written into the control store.</summary>
        public int MicrowordsWritten { get; private set; }

        /// <summary>Number of clock pairs seen, for tests and tracing.</summary>
        public int ClockPairs { get; private set; }

        /// <summary>
        /// Number of times a gate bit went high. Diagnostic: a run with many clock pairs and NO
        /// gate opens means the firmware is driving a path this link does not recognise, which is
        /// exactly how the bit-1 gate was found.
        /// </summary>
        public int GateOpens { get; private set; }

        /// <summary>
        /// Number of perform commands seen, whether or not a full microword was staged. Compare
        /// against <see cref="MicrowordsWritten"/>: performs without writes mean the staging is
        /// coming up short.
        /// </summary>
        public int PerformCommands { get; private set; }

        /// <summary>
        /// A capped log of what the firmware actually did, newest last. Off unless
        /// <see cref="TraceEnabled"/> is set, because a boot drives over a million clock pairs.
        /// <para>
        /// This exists for the same reason the ND-500 emulator keeps an instruction-history ring:
        /// when the card's own selftest says a value came back wrong, the only way to tell a
        /// protocol misunderstanding from a bookkeeping slip is to see the ORDER of operations.
        /// Clocks are excluded - they are the noise, not the signal.
        /// </para>
        /// </summary>
        public readonly System.Collections.Generic.List<string> Trace =
            new System.Collections.Generic.List<string>();

        /// <summary>Maximum entries kept in <see cref="Trace"/>.</summary>
        public int TraceLimit { get; set; } = 400;

        /// <summary>Turns <see cref="Trace"/> recording on. Off by default.</summary>
        public bool TraceEnabled { get; set; }

        private void Record(string entry)
        {
            if (!TraceEnabled || Trace.Count >= TraceLimit) { return; }
            Trace.Add(entry);
        }

        /// <summary>Address of the most recent committed microword.</summary>
        public int LastAddress => _address;

        /// <summary>
        /// Creates the link over a live ND-5000 control store.
        /// </summary>
        /// <param name="controlStore">The control store to write into. Required.</param>
        public Nd5000ControlStoreLink(IControlStoreSink controlStore)
        {
            _controlStore = controlStore ?? throw new ArgumentNullException(nameof(controlStore));
        }

        /// <summary>Clears all latched state. Does NOT clear the control store itself.</summary>
        public void Reset()
        {
            Array.Clear(_staging, 0, _staging.Length);
            _stagedCount = 0;
            _address = 0;
            _gated = false;
            _lastClock = 0;
            _latch = 0;
            _latchHigh = 0;
            _lastCommand = 0;
            MicroprogramStarts = 0;
            MicroprogramStartsAccepted = 0;
            MicroprogramStarted = false;
            StrobeCommands = 0;
            BracketCommands = 0;
            ControlStoreReads = 0;
            MicroprogramStartAddress = -1;
            _status = 0;
            _readbackIndex = 0;
            _haveReadback = false;
            MicrowordsWritten = 0;
            GateOpens = 0;
            PerformCommands = 0;
            Array.Clear(_pending, 0, _pending.Length);
            _pendingAddress = 0;
            _pendingReady = false;
            ClockPairs = 0;
        }

        /// <summary>The status byte read at 0x660000.</summary>
        public byte Status => _status;

        /// <summary>The 0x330000 latch byte - the one carrying the gate bits.</summary>
        public byte Latch => _latch;

        /// <summary>
        /// The 0x330001 latch byte. Held, not interpreted - see <see cref="WriteLatch(int,byte)"/>.
        /// </summary>
        public byte LatchHigh => _latchHigh;

        /// <summary>Writes seen at 0x330000. Diagnostic: tells a byte store from a word store.</summary>
        public int LatchWritesLow { get; private set; }

        /// <summary>Writes seen at 0x330001.</summary>
        public int LatchWritesHigh { get; private set; }

        /// <summary>
        /// Number of start-microprogram sequences seen (the <c>0x0017</c> arm).
        /// </summary>
        public int MicroprogramStarts { get; private set; }

        /// <summary>
        /// Of those, how many the ND-5000 side said it actually started. A gap between this and
        /// <see cref="MicroprogramStarts"/> means the sink stores microwords but cannot run them.
        /// </summary>
        public int MicroprogramStartsAccepted { get; private set; }

        /// <summary>Result of the most recent <see cref="IControlStoreSink.StartMicroprogram"/>.</summary>
        public bool MicroprogramStarted { get; private set; }

        // ── The halfword-count discriminator ──────────────────────────────────
        // Asked for by the station side to settle whether microword 0x3FF0's low 64 bits are
        // dropped on write or supplied by the ND-5000 hardware. Four halfwords shifted before a
        // perform means the write carries only the high half; eight means the firmware writes the
        // whole 128 bits. Nothing else distinguishes them - the read-back verify agrees with
        // itself under both stories.

        private int _halfwordsSincePerform;

        /// <summary>
        /// Halfwords shifted in the burst that ended at the last address latch, or -1 when no
        /// address phase has run since the previous perform.
        /// </summary>
        private int _halfwordsBeforeAddressLatch = -1;

        /// <summary>
        /// Halfwords shifted before each perform, paired with the address it committed to, in
        /// order. This is the raw evidence for the discriminator, not a summary of it.
        /// </summary>
        public readonly System.Collections.Generic.List<(int Address, int Halfwords)> PerformHalfwordCounts =
            new System.Collections.Generic.List<(int, int)>();

        /// <summary>Number of <see cref="CommandReclockMar"/> (ARMA) commands seen. Every access issues one.</summary>
        public int StrobeCommands { get; private set; }

        /// <summary>
        /// Number of <see cref="CommandReadReclockMir"/> (AMIRCK) control-store READS served.
        /// </summary>
        /// <remarks>
        /// The firmware read-back-verifies every word it writes, so on a clean load this should
        /// track <see cref="MicrowordsWritten"/>. A read count far above the write count means
        /// reads are happening that no write preceded.
        /// </remarks>
        public int ControlStoreReads { get; private set; }

        /// <summary>
        /// Number of <see cref="CommandModeAsdiClock"/> (<c>0x3010</c>) bracket words seen.
        /// </summary>
        /// <remarks>
        /// A WRITE issues two of these and one ARMA, a READ issues one of each. So
        /// <c>BracketCommands</c> against <see cref="StrobeCommands"/> is a cheap check that the
        /// mix of reads and writes is what a run is supposed to be doing - the kind of second
        /// number a single count can be checked against.
        /// </remarks>
        public int BracketCommands { get; private set; }

        // Which buffer each commit actually took its words from. These exist to AUDIT the model
        // rather than to serve it: several protocol claims were derived while the two latch bytes
        // were folded together, and "the suite is green" is not evidence that the reason is right.

        /// <summary>Commits sourced from the latched microword (the gate-closed-and-reopened case).</summary>
        public int CommitsFromLatch { get; private set; }

        /// <summary>Commits sourced from the live gated staging buffer.</summary>
        public int CommitsFromStaging { get; private set; }

        /// <summary>Commits sourced from the ungated shift ring.</summary>
        public int CommitsFromRing { get; private set; }

        /// <summary>
        /// Total writes to the command port that matched no modelled command word.
        /// </summary>
        /// <remarks>
        /// A denominator for <see cref="UnknownCommandCounts"/>, so a single count can be checked
        /// rather than merely believed.
        /// </remarks>
        public int UnknownCommands { get; private set; }

        /// <summary>
        /// How many times each command word was written to the command port, modelled or not.
        /// </summary>
        /// <remarks>
        /// The clock words are included, so this doubles as a shift-traffic denominator: a count
        /// that cannot be checked against anything is the one kind of number worth least.
        /// </remarks>
        public readonly System.Collections.Generic.Dictionary<ushort, int> CommandCounts =
            new System.Collections.Generic.Dictionary<ushort, int>();

        /// <summary>
        /// How many times each unrecognised command word was written to the command port.
        /// </summary>
        /// <remarks>
        /// Keyed by the raw 16-bit word. Empty is the expected state for a run that only exercises
        /// modelled paths, so a NON-empty map is the finding.
        /// </remarks>
        public readonly System.Collections.Generic.Dictionary<ushort, int> UnknownCommandCounts =
            new System.Collections.Generic.Dictionary<ushort, int>();

        /// <summary>
        /// Control-store address latched by the address phase that preceded the most recent
        /// start-microprogram sequence, or -1 if there has not been one.
        /// </summary>
        public int MicroprogramStartAddress { get; private set; } = -1;

        /// <summary>
        /// Low half of the 32-bit data pair, written to and read from <c>0x440000</c>. It takes
        /// no part in the microword - the shift engine stages through <c>0x550000</c> only - so
        /// this is a plain holding register for the <c>0x71F8</c> round trip.
        /// </summary>
        public ushort DataPairLow
        {
            get => _dataPairLow;
            set => _dataPairLow = value;
        }

        /// <summary>
        /// Handles a 16-bit write to the clock/command port 0x220000. The same port is a
        /// parallel command register and a shift clock - which one is decided by the value.
        /// </summary>
        public void WriteCommand(ushort value)
        {
            _lastCommand = value;

            // Census EVERY command word, modelled or not. The unknown-only counter added earlier
            // could not settle how often the MODELLED words fire, and that is exactly the open
            // question: ACCP-COMPLETE-REFERENCE.md lists 0x2018 as 4 per boot in one table and as
            // the closer of 20,968 transactions in another. A direct count answers it without
            // choosing between two documents. [standoff section 53/54]
            int seenCmd;
            CommandCounts.TryGetValue(value, out seenCmd);
            CommandCounts[value] = seenCmd + 1;

            if (value == ClockA || value == ClockB)
            {
                OnClockPair(value);
                return;
            }

            switch (value)
            {
                case CommandReadReclockMir:
                    // ACON 18h = AMIRCK, "ACCP reclock MIR without ECMIR" - ROM 0x7446, inside
                    // 0x741E. THIS IS THE READ STROBE. It loads the MIR FROM the addressed
                    // control-store word; 0x775A/0x77B6 then shift those eight words back in.
                    //
                    // It used to call Commit(), which meant every READ of the control store also
                    // WROTE it. That is not a subtle error - the firmware read-back-verifies every
                    // single word it loads, so a full LOAD-CONTROL-STORE performed two writes per
                    // microword, the spurious one first. Measured on the card's own command:
                    //
                    //   COMMIT cmd=0x0006 addr=0x0100 gate=0x00   the real write (WCS, ungated)
                    //   COMMIT cmd=0x0018 addr=0x0100 gate=0x04   this one, which should not exist
                    //
                    // Direction proven by the caller at ROM 0x8CE0: it writes through 0x73B2,
                    // calls 0x741E, and COMPARES the eight words that came back against its own
                    // source. See Nd5000ControlStoreWritePathTests.
                    ReadIntoMir();
                    break;

                case CommandOperation:
                    // 0x774C: a DIFFERENT operation, and treating it as a control-store write was
                    // wrong. Carved from the ROM at 0x773A:
                    //
                    //   7746  jsr     0x7776               ; shift the 128-bit microword OUT
                    //   774C  move.w  #0x2018,(0x220000)   ; the operation
                    //   7754  unlk / rts
                    //
                    // No gate, no address phase, and no 0x660000 status test - none of the three
                    // things the 0x0018 path at 0x741E does. An operation with no address cannot
                    // be a write to addressed storage, so this loads the shifted bits into a
                    // REGISTER: the MIR, which is exactly what the card's own "MIR test" and its
                    // start/stop microprogram test drive.
                    //
                    // What the old conflation cost: every 0x2018 committed to control-store
                    // address 0, several hundred times per boot, quietly overwriting word 0 - and
                    // it produced the retracted claim that booting the card loaded 281 microwords.
                    LoadMir();

                    // A MIR load consumes the shift burst that preceded it, so anything shifted
                    // after this belongs to whatever comes next. Without this boundary the
                    // halfword discriminator counts a boot's 284 MIR loads as if they were part of
                    // the next control-store access, which is how it first came out as 27,667.
                    _halfwordsSincePerform = 0;
                    break;

                case CommandMicroprogramArm:
                    // ROM 0x78FC, inside the gate and after an address phase. Arms a microprogram
                    // start at the address the phase latched.
                    //
                    // DELIBERATELY does not touch the control store, the MIR or the status byte.
                    // Recognising the command is not the same as running a microengine, and the
                    // firmware's own start/stop test would happily print "completed OK" if this
                    // faked one - the test's only pass condition is that word[6] of the read-back
                    // buffer comes back 0x0100, so anything invented here becomes a fabricated
                    // pass. Until something executes microcode, the honest outcome is the failure
                    // the card already reports.
                    MicroprogramStarts++;
                    MicroprogramStartAddress = _address;

                    // Hand it to the ND-5000 side. Whether anything runs is THEIR answer, not a
                    // value invented here - a sink that only stores microwords says false, and the
                    // card then reports the failure it should.
                    MicroprogramStarted = _controlStore.StartMicroprogram(_address);
                    if (MicroprogramStarted) { MicroprogramStartsAccepted++; }

                    Record($"MICRO-ARM addr=0x{_address:X4} started={MicroprogramStarted}");
                    break;

                case CommandWriteControlStore:
                    // ACON 6h = WCS, "write control store" - ND-05.020.01 p.113 table 9.
                    //
                    // THIS IS THE CONTROL-STORE WRITE, and the only one in the firmware. ROM
                    // 0x73B2 (24 callers):
                    //
                    //   73BE  jsr 0x76E6    address phase -> ARMA latches the MAR
                    //   73C4  jsr 0x7776    shift the eight words at 0x1144F0 OUT
                    //   73CA  0x3010        MODE+ASDI+MDCLK - open the bracket
                    //   73D2  0x0006        WCS  <-- here
                    //   73DA  0x0010        MDCLK - close the bracket
                    //
                    // There is NO GATE anywhere in that routine, which is why the words arrive
                    // ungated and the commit takes them from the shift ring.
                    //
                    // Proven a write, rather than named one: the caller at 0x8CE0 calls 0x73B2,
                    // then calls the READ at 0x741E, then compares the eight words it brought back
                    // against its own source and prints an error on mismatch.
                    Commit(value);
                    break;

                case CommandReclockMar:
                    // ACON 15h = ARMA, "ACCP reclock MAR" - ROM 0x7728, the end of the address
                    // phase at 0x76E6. THE ADDRESS IS LATCHED HERE.
                    //
                    // It used to be latched on 0x3010, and that is wrong in a way that only shows
                    // on the write path. 0x3010 is MODE+ASDI+MDCLK, a generic bracket, and a write
                    // issues it TWICE: once inside the address phase and once immediately before
                    // WCS. At the second one the most recent word on 0x550000 is the last word of
                    // the MICROWORD, so latching there overwrote the address with data. ARMA is
                    // issued once, in the address phase only, which is what makes it the latch.
                    //
                    // The word most recently written to 0x550000 is the address: the phase writes
                    // it once and then drives sixteen clock pairs without touching the port again.
                    _address = _dataPairHigh & (_controlStore.WordCount - 1);
                    _pendingAddress = _address;

                    StrobeCommands++;

                    // The address arrived through the SAME 0x550000 port as the microword halves,
                    // so it is sitting in the shift ring as the newest entry. Remember that, so a
                    // following perform takes the eight words BEFORE it rather than including it.
                    //
                    // This is also what the old "the address is the NINTH gated word" reading was
                    // really seeing: the firmware does write it ninth, right after the eight
                    // halves. It is the address PHASE doing so, not a ninth part of the microword.
                    _addressIsNewestInRing = true;

                    // THE DISCRIMINATOR, measured at the right moment. Counting halfwords "since
                    // the previous perform" is useless here - a boot drives 284 MIR loads between
                    // control-store accesses, so that count came out in the tens of thousands. The
                    // address phase is the boundary that matters: the firmware shifts the microword
                    // out, THEN latches the address, THEN performs. So the burst belonging to this
                    // access is whatever was shifted up to this point, less the address word itself
                    // (which travels through the same 0x550000 port).
                    _halfwordsBeforeAddressLatch = _halfwordsSincePerform - 1;

                    // Reset AT the address latch, not only at the perform. The address phase is the
                    // per-access boundary, and the firmware issues MULTIPLE address latches with no
                    // perform between them (the read-back verify's 0x2010/0x2011 walk and the
                    // start/stop test's arm sequence both do). Resetting only at the perform let
                    // those cumulate - the counts came out 13410 / 147519 for what should each be
                    // one access's burst. Now each latch measures only the halfwords shifted since
                    // the previous latch, so a real control-store write reads its 8 (proven against
                    // the SHIFT burst trace, 2026-08-09) and the non-write phases read their own
                    // small bursts instead of a running total. [halfword discriminator fix]
                    _halfwordsSincePerform = 0;

                    Record($"ADDR-LATCH {_address:X4} halfwords={_halfwordsBeforeAddressLatch}");
                    break;

                case CommandModeAsdiClock:
                    // ACON 0x3010 = MODE + ASDI + MDCLK. NOT an address latch - see
                    // CommandReclockMar above, which is where the address is taken now.
                    //
                    // It is the OPENING half of a generic bracket: the same command code issued
                    // first with MODE and ASDI asserted and then bare. The firmware uses that shape
                    // six times, and only two of them have anything to do with the control store:
                    //
                    //   0x300F ... 0x000F   around ALWAD / ADWRQ / ADRRQ / ARIA (MFbus memory)
                    //   0x3010 ... 0x0010   around ARMA   (address phase, ROM 0x7714)
                    //   0x3010 ... 0x0010   around WCS    (the write commit, ROM 0x73CA)
                    //
                    // Reading it as "latch the address" made every write latch a second, bogus
                    // address off the last data word. Counted, not acted on.
                    BracketCommands++;
                    break;

                case CommandVerify:
                    // 0x775A: begin a read-back verify. Rewind the read-back cursor so the
                    // following 0x2011 sequence walks the committed microword from word 0, and
                    // switch 0x550000 from "high half of the data pair" to "microword being
                    // shifted back in".
                    _readbackIndex = 0;
                    _readbackActive = true;
                    Record($"VERIFY   addr=0x{_address:X4} lowHalf=0x{_dataPairLow:X4}");
                    break;

                case CommandShiftInWord:
                    // 0x77B6 issues this before EACH word it reads back. Advancing here is what
                    // makes successive reads of 0x550000 return successive words.
                    if (_readbackIndex < WordsPerMicroword) { _readbackIndex++; }
                    break;

                default:
                    // Any other parallel command word. Not modelled - and deliberately not
                    // guessed at. Recorded by the caller's trace if one is attached.
                    //
                    // COUNTED since 2026-08-30. The address-0 window in the ACCP selftest shows a
                    // group of eight halfwords receiving its address phase and then NEVER being
                    // committed (standoff section 50): under the ROM's own order - data shifted,
                    // then jsr 0x76E6 address phase, then move.w #0x0018 perform - that group was
                    // due a commit and did not get one. A write completed by a word that lands
                    // here is dropped in exactly that way and leaves no other trace, which is why
                    // only 8 microwords ever arrive. Naming the word turns "writes are dropped"
                    // into "writes are completed by 0xNNNN", which is answerable.
                    UnknownCommands++;
                    int seenBefore;
                    UnknownCommandCounts.TryGetValue(value, out seenBefore);
                    UnknownCommandCounts[value] = seenBefore + 1;

                    // Trace only the FIRST sighting of each distinct word. The trace already runs
                    // to 233k entries on a boot, so an unconditional record here would bury the
                    // signal it exists to surface; bounded by the number of DISTINCT words, the
                    // line is always readable.
                    if (seenBefore == 0)
                    {
                        Record($"CMD?     0x{value:X4} (first sighting; not modelled)");
                    }

                    break;
            }

            _lastClock = 0;
        }

        /// <summary>
        /// Counts a clock edge and, on the second edge of a pair, one shift step. The phase
        /// ORDER is what distinguishes a write sequence from a read sequence, so it is checked
        /// rather than assumed.
        /// </summary>
        private void OnClockPair(ushort edge)
        {
            if (_lastClock == 0)
            {
                _lastClock = edge;
                return;
            }

            if (_lastClock != edge)
            {
                ClockPairs++;
            }

            _lastClock = 0;
        }

        /// <summary>
        /// Handles a 16-bit write to the data staging port 0x550000. During the address phase
        /// this is the control-store address; while gated it is one word of the microword.
        /// </summary>
        public void WriteData(ushort value)
        {
            // Any write to the staging port ends a read-back and refreshes the pair's high half.
            _readbackActive = false;
            _dataPairHigh = value;

            if (!_gated)
            {
                // Ungated writes must NOT touch the gated staging buffer or the address: the
                // address arrives INSIDE the gate as the ninth word (see below), and an ungated
                // write between the shift and the perform used to reset the count to zero, which
                // is why a typed LOAD-CONTROL-STORE performed but stored nothing.
                //
                // They are not inert, though. Besides carrying the 32-bit data pair's high half
                // (above), this is where 0x7776 shifts a microword out ahead of a 0x2018 MIR load,
                // so keep the most recent eight. See _mirShift for why a ring and not a count.
                // A fresh shift means whatever address was latched is no longer the newest entry.
                _addressIsNewestInRing = false;

                // THE DISCRIMINATOR the station side asked for: how many 16-bit halfwords the
                // firmware actually shifts out before it performs. A 128-bit microword is eight.
                // FOUR would mean the write only ever carries the high 64 bits and the low half is
                // supplied by the ND-5000 hardware; EIGHT means the firmware writes all of it and
                // nothing is lost. Counting is the only way to tell - both stories predict a
                // working read-back, because the read-back verify reads the same place either way.
                _halfwordsSincePerform++;
                _mirShift[_mirShiftIndex] = value;
                _mirShiftIndex = (_mirShiftIndex + 1) % RingSlots;
                if (_mirShiftCount < RingSlots) { _mirShiftCount++; }
                // Each ungated halfword, so a trace shows the RAW burst an access shifted -
                // the ring-copy offset questions (which eight words did the commit take?) are
                // unanswerable from COMMIT lines alone. Trace-gated, so boots stay quiet.
                Record($"SHIFT    {value:X4}");
                return;
            }

            if (_stagedCount < WordsPerMicroword)
            {
                _staging[_stagedCount++] = value;
                if (_stagedCount == 1) { Record($"STAGE0   {value:X4}"); }
                return;
            }

            if (_stagedCount == WordsPerMicroword)
            {
                // THE NINTH GATED WORD IS THE CONTROL-STORE ADDRESS. Measured 2026-08-04 by
                // typing the card's own command at its prompt:
                //
                //   LOAD-CONTROL-STORE 100 1122 3344 5566 7788 99AA BBCC DDEE F001
                //
                // produced eight staged words 1122..F001 followed by a ninth write of 0100 -
                // exactly the address typed. The same shape appears throughout the boot trace,
                // where the ninth words run 000B, 0016, 0021, 002C, 0037: addresses stepping by
                // 11, not the stray data they were first taken for.
                _address = value & (_controlStore.WordCount - 1);
                _stagedCount++;                 // 9 - marks "microword plus address complete"

                // LATCH the completed microword. The firmware closes and reopens the gate
                // between finishing the shift and issuing the perform, and a gate opening starts
                // a fresh word - so without this latch the perform found an empty buffer and a
                // typed LOAD-CONTROL-STORE stored nothing despite the card printing "- OK -".
                // The carve's own name for these registers is "BUFFERED CI-bit groups".
                Array.Copy(_staging, _pending, WordsPerMicroword);
                _pendingAddress = _address;
                _pendingReady = true;

                Record($"ADDRESS  {value:X4}");
                return;
            }

            // Anything past the ninth word is genuinely unexpected - record it rather than fold
            // it into the microword on a guess.
            Record($"EXTRA    {value:X4} (staged already {_stagedCount})");
        }

        /// <summary>
        /// The value the firmware reads back from the data staging port. Returns the committed
        /// microword word by word as 0x2011 walks the cursor; zero before anything is committed,
        /// which is what "nothing to verify" looks like.
        /// </summary>
        public ushort ReadData()
        {
            // Outside a read-back the high half of the 32-bit data pair is what 0x550000 holds.
            if (!_readbackActive) { return _dataPairHigh; }

            if (!_haveReadback) { return 0; }

            int index = _readbackIndex - 1;
            if (index < 0) { index = 0; }
            if (index >= WordsPerMicroword) { index = WordsPerMicroword - 1; }

            // The firmware uses ONE verify sequence (0x2010 + 0x77B6) for both operations, so what
            // it is verifying depends on what was last done. After a 0x2018 that is the MIR; after
            // a 0x0018 it is the addressed control-store word.
            if (_readbackFromMir)
            {
                ulong mirHalf = index < 4 ? MirHi : MirLo;
                int mirShift = 48 - ((index & 3) * 16);
                return (ushort)((mirHalf >> mirShift) & 0xFFFF);
            }

            // Read the word that lives AT THE ADDRESS, not whatever was staged last. The
            // firmware's Control Store sample test states an address and expects the word stored
            // there; serving it from the staging buffer returns the most recent write instead,
            // which is a different word as soon as anything else has been written.
            if (_controlStore.TryReadWord(_address, out ulong hi, out ulong lo))
            {
                ulong half = index < 4 ? hi : lo;
                int shift = 48 - ((index & 3) * 16);
                return (ushort)((half >> shift) & 0xFFFF);
            }

            // Nothing stored there. Fall back to the staging buffer, which is what a read-back
            // immediately after a write sees before anything else has happened.
            return _staging[index];
        }

        /// <summary>
        /// Gives a register of the link, most of which the ACCP can only write.
        /// </summary>
        /// <param name="channel">
        /// Not used, there is one set.
        /// </param>
        /// <param name="registerIndex">
        /// An <see cref="Nd5000LinkRegister"/>.
        /// </param>
        /// <returns>
        /// The register. Nothing changes.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            switch ((Nd5000LinkRegister)registerIndex)
            {
                case Nd5000LinkRegister.ControlDecoder: return _lastCommand;
                case Nd5000LinkRegister.ModeRegister: return (ushort)((_latch << 8) | _latchHigh);
                case Nd5000LinkRegister.DataLow: return _dataPairLow;
                case Nd5000LinkRegister.DataHigh: return ReadData();
                case Nd5000LinkRegister.ControlStoreAddress: return (ushort)_address;
            }

            int word = registerIndex - (int)Nd5000LinkRegister.MicroInstruction0;
            if (word < 0 || word >= WordsPerMicroword) return 0;
            return (ushort)((word < 4 ? MirHi : MirLo) >> (48 - ((word & 3) * 16)));
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <summary>
        /// Handles a write to the 0x330000 control latch. Bit 2 going high opens a
        /// control-store operation; going low closes it.
        /// </summary>
        public void WriteLatch(byte value) => WriteLatch(0, value);

        /// <summary>
        /// Writes one of the TWO latch bytes.
        /// </summary>
        /// <param name="offset">0 for the gate latch at <c>0x330000</c>, 1 for <c>0x330001</c>.</param>
        /// <param name="value">The byte written.</param>
        /// <remarks>
        /// <para>
        /// <b>These are two different registers and must not be folded together.</b> They have
        /// separate RAM shadows in the firmware - <c>0x001144EE</c> for <c>0x330000</c> and
        /// <c>0x001144EF</c> for <c>0x330001</c> - and the start/stop microprogram sequence drives
        /// them independently in the same breath (carved from ROM <c>0x78CA</c>):
        /// </para>
        /// <code>
        /// 78da  move.b (0x001144EF).l,D0     ; the 0x330001 shadow
        /// 78e2  bclr   #1,D1
        /// 78e6  move.b D1,(0x00330001).l     ; 0x330001 bit 1 cleared
        /// 78ec  move.b (0x001144EE).l,D2     ; the 0x330000 shadow
        /// 78f2  bset   #2,D2
        /// 78f6  move.b D2,(0x00330000).l     ; 0x330000 gate bit set
        /// </code>
        /// <para>
        /// Folding them meant every <c>0x330001</c> write was read as a gate change: the
        /// <c>bclr #1</c> above cleared <see cref="GateBitAlternate"/> and closed the gate in the
        /// middle of a sequence that was setting it. <b>Only offset 0 carries the gate bits.</b>
        /// </para>
        /// <para>
        /// The meaning of the <c>0x330001</c> bits is NOT modelled - the sequence sets and clears
        /// bits 0..3 and ORs in <c>0x5C</c>, and nothing carved so far says what they select. The
        /// byte is held and exposed as <see cref="LatchHigh"/> so a test can see it; guessing at
        /// the bits would be inventing hardware.
        /// </para>
        /// <para>
        /// <b>OPEN, and bigger than it looks: the gate still follows whichever byte was written
        /// last, which the carve says is wrong.</b> Both gate bits provably live in
        /// <c>0x330000</c> - the console path sets bit 2 (ROM <c>0x7434</c>) and the boot path sets
        /// bit 1 (ROM <c>0x765A</c>, <c>bset #1,(0x001144EE)</c>), and BOTH store that shadow to
        /// <c>0x330000</c>. Gating on <c>0x330000</c> alone is therefore the correct model, and it
        /// FAILS: the typed <c>LOAD-CONTROL-STORE</c> then stages nothing.
        /// </para>
        /// <para>
        /// The reason is measured. Over a boot plus one typed command the two bytes see
        /// <b>208</b> writes at <c>0x330000</c> and <b>42,297</b> at <c>0x330001</c>, and the odd
        /// byte holds bit 1 set almost permanently (it flips between <c>0x53</c> and <c>0x13</c> -
        /// bit 6 is the AOB strobe). Folding the two bytes together therefore held the gate open
        /// across the whole shift sequence <b>by accident</b>, and the "address is the NINTH GATED
        /// word" model was derived under that accident. Split the registers correctly and the
        /// words shift out UNGATED, so they never reach the staging buffer at all.
        /// </para>
        /// <para>
        /// So the staging model and the fold are entangled: the address phase runs in its own
        /// routine (<c>0x76E6</c>) BEFORE the gate opens, which does not match "ninth gated word".
        /// Untangling them is real work and must not be attempted as a one-line change - hence the
        /// deliberate decision to keep the old gating here while recording both bytes separately.
        /// </para>
        /// </remarks>
        public void WriteLatch(int offset, byte value)
        {
            bool wasGated = _gated;

            if (offset == 0) { LatchWritesLow++; _latch = value; }
            else { LatchWritesHigh++; _latchHigh = value; }

            // THE GATE IS 0x330000 ONLY. Both gate bits provably live there - the console path
            // sets bit 2 (ROM 0x7434) and the boot path sets bit 1 (ROM 0x765A), and both store
            // the same 0x001144EE shadow to 0x330000. Writes to 0x330001 are a different register
            // and no longer touch the gate.
            //
            // This became safe only once the address stopped depending on the gate. The old model
            // took the address as the ninth GATED word, which needed the gate open across the
            // whole shift - and it only ever was because the two latch bytes were folded and
            // 0x330001 holds bit 1 set almost permanently (42,297 writes against 208). The real
            // address phase at 0x76E6 writes the address to 0x550000 and latches it with ARMA
            // (0x0015), before any gate opens. See CommandReclockMar.
            _gated = (_latch & GateMask) != 0;
            if (_gated) { GateOpens++; }

            // Only a gate CLOSING with words still staged is worth a trace entry. The firmware
            // toggles this latch constantly - bit 6 is the AOB strobe, so it flips between 0x53
            // and 0x13 on almost every operation - and recording every transition buries the
            // commits that actually matter under thousands of lines.
            if (_gated != wasGated && !_gated && _stagedCount > 0)
            {
                Record($"GATE-OFF staged={_stagedCount} addr=0x{_address:X4}");
            }

            if (_gated && !wasGated)
            {
                // Gate opening starts a fresh microword. The address was latched in the phase
                // before the gate, so it is deliberately NOT cleared here.
                _stagedCount = 0;
            }
        }

        /// <summary>
        /// Performs the staged control-store write and reports success in the status byte.
        /// <para>
        /// This is the moment the ACCP firmware's LOAD-CONTROL-STORE becomes real: the 128 bits
        /// it shifted out land in the ND-5000's control store. Bit 0 of 0x660000 is set only
        /// when a full microword was actually staged, so a short or empty sequence still reports
        /// the error the firmware expects rather than a fabricated OK.
        /// </para>
        /// </summary>
        /// <summary>
        /// Loads the microinstruction register from the words most recently shifted out ungated
        /// (the <c>0x2018</c> operation at ROM <c>0x774C</c>).
        /// </summary>
        /// <remarks>
        /// Deliberately does NOT touch the control store and does NOT set the <c>0x660000</c>
        /// status bit: the firmware never tests a status after this command, so setting one would
        /// be inventing a signal. If fewer than eight words have been shifted, nothing is loaded -
        /// a partial MIR is not a thing the hardware can produce, and silently padding it would
        /// hide a protocol misunderstanding behind a plausible value.
        /// </remarks>
        private void LoadMir()
        {
            // WHERE THE WORDS ARE depends on whether the gate happened to be open, and it is NOT
            // safe to assume either way. MEASURED: a boot shifts its microword out with gate bit 1
            // already open (the 0x764E path holds the gate across the whole sequence), so the
            // words land in the gated staging buffer; the console path shifts ungated and they
            // land in the ring. Reading only the ring gave MirLoads = 0 on a real boot - the
            // firmware refuted the ungated assumption on the first run.
            //
            // So: take the eight words most recently shifted out, wherever they went.
            ushort[] source;
            if (_stagedCount >= WordsPerMicroword)
            {
                source = _staging;
            }
            else if (TryCopyRing(_addressIsNewestInRing ? 1 : 0, _pending))
            {
                source = _pending;
            }
            else
            {
                Record($"MIR-SHORT staged={_stagedCount} ring={_mirShiftCount}");
                return;
            }

            ulong hi = 0;
            ulong lo = 0;
            for (int i = 0; i < 4; i++)
            {
                hi = (hi << 16) | source[i];
            }
            for (int i = 4; i < WordsPerMicroword; i++)
            {
                lo = (lo << 16) | source[i];
            }

            MirHi = hi;
            MirLo = lo;
            MirLoaded = true;
            MirLoads++;

            // A verify after this command must read the MIR back, not the control store.
            _readbackFromMir = true;
            _haveReadback = true;
            _readbackIndex = 0;

            // Start a fresh microword, for the same measured reason the addressed path does: the
            // firmware shifts and operates MORE THAN ONCE inside a single gate window, and leaving
            // the count at 8 makes the next operation re-use the stale buffer.
            _stagedCount = 0;
            _mirShiftCount = 0;

            Record($"MIR      {hi:X16}{lo:X16}");
        }

        /// <summary>
        /// Serves ACON <c>AMIRCK</c>: load the MIR from the addressed control-store word.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The read half of the protocol, ROM <c>0x741E</c>. It reads; it must never write. The
        /// status bit at <c>0x660000</c> bit 0 is EARNED here exactly as it is on a write: set when
        /// the sink actually holds a word at the address, cleared when it does not. A read of an
        /// address nothing has written is a real failure and the firmware is entitled to see it -
        /// holding the bit high regardless would be the same fabricated pass this class was built
        /// to avoid.
        /// </para>
        /// <para>
        /// The eight words then leave through <c>0x775A</c> / <c>0x77B6</c>, which read the sink
        /// through <see cref="IControlStoreSink.TryReadWord"/> - so nothing here needs to stage
        /// them.
        /// </para>
        /// </remarks>
        private void ReadIntoMir()
        {
            ControlStoreReads++;

            ulong hi;
            ulong lo;
            if (_controlStore.TryReadWord(_address, out hi, out lo))
            {
                MirHi = hi;
                MirLo = lo;
                MirLoaded = true;

                // A verify after a read walks the CONTROL STORE at this address, not the MIR
                // buffer a 0x2018 would have loaded.
                _readbackFromMir = false;
                _haveReadback = true;
                _readbackIndex = 0;
                _status |= StatusOperationOkBit;
                Record($"CS-READ  addr=0x{_address:X4} {hi:X16}{lo:X16}");
            }
            else
            {
                _status = (byte)(_status & ~StatusOperationOkBit);
                Record($"CS-READ  addr=0x{_address:X4} NOTHING STORED");
            }

            _halfwordsBeforeAddressLatch = -1;
            _halfwordsSincePerform = 0;
        }

        private void Commit(ushort command)
        {
            PerformCommands++;

            // Record the discriminator BEFORE anything can reset it, and record it whether or not
            // the commit goes on to succeed - a perform that finds too few words is exactly the
            // case the count is meant to expose.
            if (PerformHalfwordCounts.Count < 2000)
            {
                // The burst measured at the address phase, which is the one belonging to THIS
                // access. -1 means no address phase preceded this perform at all.
                PerformHalfwordCounts.Add((_address, _halfwordsBeforeAddressLatch));
            }
            _halfwordsBeforeAddressLatch = -1;
            _halfwordsSincePerform = 0;

            // Prefer the LATCHED word: a complete microword survives the gate closing and
            // reopening, which the live staging buffer does not. Fall back to the live buffer
            // when eight words are sitting there and no latch has been taken - that is the
            // "perform twice inside one gate" shape the boot uses.
            ushort[] source;
            int address;
            if (_pendingReady)
            {
                CommitsFromLatch++;
                source = _pending;
                address = _pendingAddress;
            }
            else if (_stagedCount >= WordsPerMicroword)
            {
                CommitsFromStaging++;
                source = _staging;
                address = _address;
            }
            else if (TryCopyRing(_addressIsNewestInRing ? 1 : 0, _pending))
            {
                CommitsFromRing++;
                // The words were shifted out UNGATED. That is the normal case once gating follows
                // 0x330000 alone: 0x7776 shifts before the gate opens, so nothing lands in the
                // staging buffer. Take them from the ring - the shift engine is the same one, and
                // which buffer caught the words is bookkeeping, not protocol. The address comes
                // from the 0x3010 latch, and is skipped if it is still sitting on top of the ring.
                source = _pending;
                address = _address;
            }
            else
            {
                _status = (byte)(_status & ~StatusOperationOkBit);
                return;
            }

            // Assemble 128 bits from 8 big-endian 16-bit words: word 0 is the most significant.
            ulong hi = 0;
            ulong lo = 0;
            for (int i = 0; i < 4; i++)
            {
                hi = (hi << 16) | source[i];
            }
            for (int i = 4; i < WordsPerMicroword; i++)
            {
                lo = (lo << 16) | source[i];
            }

            Record($"COMMIT cmd=0x{command:X4} addr=0x{address:X4} gate=0x{_latch:X2} {hi:X16}{lo:X16}");
            _controlStore.WriteWord(address, hi, lo);
            _address = address;
            _pendingReady = false;
            MicrowordsWritten++;
            _haveReadback = true;

            // An addressed write is now the thing a verify should read back, not the MIR.
            _readbackFromMir = false;
            _readbackIndex = 0;
            _status |= StatusOperationOkBit;

            // Start a fresh microword. The firmware performs MORE THAN ONCE inside a single gate
            // window - it stages eight words, performs, then stages eight more and performs again
            // without touching the gate. Leaving the count at 8 made the second perform re-commit
            // the stale buffer, so the card's MIR test read back the control-store pattern
            // instead of its own. Measured from the link trace, 2026-08-04.
            _stagedCount = 0;
        }
    }
}
