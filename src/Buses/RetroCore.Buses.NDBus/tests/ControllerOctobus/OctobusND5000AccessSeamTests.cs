//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using AccessModule = RetroCore.CPU.Microcode.ND5000UC.AccessModule;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    /// <summary>
    /// The ACCP station &lt;-&gt; ND-5000 access-module seam: proves that a word the
    /// ACCP stages is actually visible to the microprogram, and that a word the
    /// microprogram writes actually reaches the ACCP.
    /// </summary>
    /// <remarks>
    /// <para><b>Why these exist as their own fixture</b></para>
    /// AOB, AIB, AOBF, AIBF and ATRAP are ONE set of hardware flip-flops, but they
    /// were modelled twice - once in the station and once in
    /// <see cref="AccessModule"/> - with nothing connecting them. The microcode only
    /// ever reads the access module, so everything the ACCP staged was invisible to
    /// it. Every test here fails if that wire is removed.
    /// <para>
    /// The seam is driven with a bare <see cref="AccessModule"/> rather than a real
    /// CpuND5000UC plus a microcode image: the module has no dependencies, so the wire
    /// can be proven without the cost and flakiness of standing up a CPU.
    /// </para>
    /// <para><b>Frame format</b></para>
    /// Software format, ND-05.020.01 Appendix 2 section 2.5: bit 15 = C, bit 14 = B,
    /// bits 13-8 = station, bit 7 = E, bit 6 = K, bit 5 = M, bit 4 = S,
    /// bits 3-0 = number.
    /// </remarks>
    [TestFixture]
    public class OctobusND5000AccessSeamTests
    {
        private const ushort C = 0x8000;   // control bit
        private const ushort K = 0x0040;   // kick bit

        /// <summary>
        /// AFLAG bit 9 = AOBF, confirmed against the real B30 by the 2026-08-04 sweep.
        /// </summary>
        private const int AobfBit = 9;

        /// <summary>
        /// AFLAG bit 5 = async trap, which is also where ATRAP lands.
        /// </summary>
        private const int AtrapBit = 5;

        private static ushort Frame(ushort flags, byte station, byte info)
        {
            return (ushort)(flags | ((station & 0x3F) << 8) | info);
        }

        /// <summary>
        /// Build a station with an access module already adopted, kicks enabled.
        /// </summary>
        /// <param name="access">
        /// Receives the adopted module.
        /// </param>
        /// <returns>
        /// The station.
        /// </returns>
        private static OctobusND5000Station NewWiredStation(out AccessModule access)
        {
            OctobusND5000Station station = new OctobusND5000Station();
            access = new AccessModule();
            station.AttachAccessModule(access);
            station.EnableKicks();
            return station;
        }

        [Test]
        public void StagedWord_IsVisibleToTheMicroprogram()
        {
            OctobusND5000Station station = NewWiredStation(out AccessModule access);

            // Nothing staged yet - the module must agree.
            Assert.That(access.AobFull, Is.EqualTo(0), "AOBF set before anything was staged");

            station.HandleFrame(Frame(C | K, 1, 1), 1);

            Assert.That(station.Aobf, Is.True, "station did not stage the kick");
            Assert.That(access.AobFull, Is.EqualTo(1),
                "the ACCP staged a word but the microprogram cannot see it - the seam is not wired");
            // A kick word is never zero (kicks are framed 0o1005nn), so a zero AOB here
            // means the flag crossed but the DATA did not.
            Assert.That(access.Aob, Is.Not.EqualTo(0u),
                "AOBF crossed the seam but the AOB data did not");
        }

        [Test]
        public void StagedWord_ShowsUpInTheAflagWordTheMicrocodeReads()
        {
            OctobusND5000Station station = NewWiredStation(out AccessModule access);
            station.HandleFrame(Frame(C | K, 1, 1), 1);

            uint aflag = access.ReadAflag();

            Assert.That(aflag & (1u << AobfBit), Is.Not.EqualTo(0u),
                "AFLAG bit 9 clear with a word staged - the ACCP_READ spin would never exit");

            // A kick carries ATRAP, and ATRAP is AFLAG bit 5 (ATRAP_CHK1 @0o16601 ->
            // TRAP_ATRP1 @0o16614). Before the seam existed this bit could never be set
            // by anything the ACCP did.
            Assert.That(station.Atrap, Is.True, "a kick should raise ATRAP");
            Assert.That(aflag & (1u << AtrapBit), Is.Not.EqualTo(0u),
                "ATRAP raised by the ACCP is not visible at AFLAG bit 5");
        }

        /// <summary>
        /// AFLAG bit 12 = OMESS ("octobus kick / message pending"), the access module's
        /// OcbPending. SCAN_ACCP1 @0o16560 tests it and goes TRAP_OCBAK -> TRAP_OMESS ->
        /// OCB_MES_K, whose exact match on 0o100501 (0x8141) short-circuits to ACTIVATE.
        /// Until 2026-09-08 the station kept OMESS to itself, so every kick arrived with
        /// ATRAP only and SCAN_ACCP2 sent it down the async-trap path (TRAP_OCBA ->
        /// TRAP_ATRP -> NOTREC 0x87): on the octobus ladder (ND5000UC run662) the CPU looped
        /// there on every IDLE pass and the process SINTRAN started with `run` never ran.
        /// </summary>
        [Test]
        public void KickWord_RaisesOmess_AtAflagBit12_AndTheReadTakesItDown()
        {
            const int OmessBit = 12;
            OctobusND5000Station station = NewWiredStation(out AccessModule access);

            station.HandleFrame(Frame(C | K, 1, 1), 1);   // kick 1 = N100KICK, 0x8141

            uint aflag = access.ReadAflag();
            Assert.That(station.Omess, Is.True, "a kick should raise OMESS on the station side");
            Assert.That(aflag & (1u << OmessBit), Is.Not.EqualTo(0u),
                "OMESS raised by a kick is not visible at AFLAG bit 12 - SCAN_ACCP1 can never dispatch it as a kick");
            Assert.That(aflag & (1u << AtrapBit), Is.Not.EqualTo(0u), "a kick still carries ATRAP");

            uint word = access.ReadAob();
            Assert.That(word, Is.EqualTo(0x8141u), "kick 1 from station 1 is the framed word 0o100501");
            Assert.That(access.ReadAflag() & (1u << OmessBit), Is.EqualTo(0u),
                "OMESS survived the AOB read - the next IDLE pass would re-enter TRAP_OCBAK for a consumed kick");

            // A second, queued kick must bring its own OMESS across with the refill.
            station.HandleFrame(Frame(C | K, 1, 1), 1);
            station.HandleFrame(Frame(C | K, 1, 6), 1);
            access.ReadAob();
            Assert.That(access.ReadAflag() & (1u << OmessBit), Is.Not.EqualTo(0u),
                "the refilled kick lost its OMESS on the way across the seam");
        }

        /// <summary>
        /// A kick that arrives while the microword CPU is PARKED by the C# MON seam (Stopped=1)
        /// is counted and handed to KickReceived, but not queued into AOB: a parked CPU never
        /// consumes AOB, so kicks would pile up and be delivered as one burst at the unpark.
        /// ND5000UC run666 (2026-09-08): 77 kick-1 words hit the microcode in the microwords after
        /// `run`'s 3START, each nesting OCB_MES_K -> ACTIVATE -> LOCK_QUE -> LOCK_COM2 while
        /// SINTRAN still held X5SEM, and the 4-deep microcode stack was destroyed. Real hardware
        /// never parks. Once the CPU runs again, kicks go into AOB as before.
        /// </summary>
        [Test]
        public void KickWhileTheMicrowordCpuIsParked_IsCountedButNotQueued()
        {
            OctobusND5000Station station = new OctobusND5000Station();
            RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC cpu = new RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC();
            RetroCore.CPU.Microcode.ND5000UC.ArrayMicroMemory mem = new RetroCore.CPU.Microcode.ND5000UC.ArrayMicroMemory(64 * 1024);
            cpu.Memory = mem;
            station.AttachMicrocodeCpu(cpu, mem, startRunThread: false);
            station.EnableKicks();
            AccessModule access = cpu.Regs.Access;
            int received = 0;
            station.KickReceived += _ => received++;

            cpu.State.Stopped = 1;   // parked by the MON seam
            station.HandleFrame(Frame(C | K, 1, 1), 1);
            Assert.That(received, Is.EqualTo(1), "the kick must still reach the C# path (KickReceived -> DrainDoorbells)");
            Assert.That(station.KickCounts[1], Is.EqualTo(1), "the kick must still be counted");
            Assert.That(access.AobFull, Is.EqualTo(0), "a kick must not be staged into AOB while the CPU is parked");
            Assert.That(station.KicksNotQueuedWhileParked, Is.EqualTo(1));

            cpu.State.Stopped = 0;   // running again
            station.HandleFrame(Frame(C | K, 1, 1), 1);
            Assert.That(received, Is.EqualTo(2));
            Assert.That(access.AobFull, Is.EqualTo(1), "with the CPU running a kick is staged into AOB");
            Assert.That(access.ReadAob(), Is.EqualTo(0x8141u));
            Assert.That(station.KicksNotQueuedWhileParked, Is.EqualTo(1), "only the parked-time kick was withheld");
        }

        [Test]
        public void MicroprogramReadingAob_FreesTheBufferOnBothSides()
        {
            OctobusND5000Station station = NewWiredStation(out AccessModule access);
            station.HandleFrame(Frame(C | K, 1, 1), 1);

            uint value = access.ReadAob();

            Assert.That(value, Is.Not.EqualTo(0u), "the read returned nothing - no word had crossed");
            Assert.That(access.AobFull, Is.EqualTo(0), "AOBF still set after the microprogram read AOB");
            Assert.That(station.Aobf, Is.False,
                "the ACCP still believes AOB is full after the microprogram drained it");
            Assert.That(access.Atrap, Is.EqualTo(0), "ATRAP survived an AOB read");
        }

        [Test]
        public void QueuedWord_RefillsAcrossTheSeamWhenTheFirstIsRead()
        {
            OctobusND5000Station station = NewWiredStation(out AccessModule access);

            // Two kicks: the second has to queue because AOB is still full.
            station.HandleFrame(Frame(C | K, 1, 1), 1);
            station.HandleFrame(Frame(C | K, 1, 2), 1);

            access.ReadAob();

            // The ACCP tops AOB up from its queue - and that refill must cross the seam
            // too, otherwise multi-word replies stall after the first word.
            Assert.That(station.Aobf, Is.True, "the ACCP did not refill AOB from its queue");
            Assert.That(access.AobFull, Is.EqualTo(1),
                "the refilled word never reached the microprogram - a multi-word reply would stall");
        }

        [Test]
        public void MicroprogramWritingAib_ReachesTheAccp()
        {
            OctobusND5000Station station = NewWiredStation(out AccessModule access);

            // Kicks enabled and ACCPTRAP clear: the ACCP forwards the word straight to
            // the octobus and consumes it, so AIBF must come back down (RAIBF). That
            // clear is what the microcode's ACCP_WRITE spin waits for.
            access.WriteAib(0x1234);

            Assert.That(access.AibFull, Is.EqualTo(0),
                "AIBF never cleared - the ACCP never saw the word and ACCP_WRITE would spin forever");
            Assert.That(station.Aibf, Is.False, "the ACCP still holds AIB busy");
        }

        [Test]
        public void MasterClear_ClearsTheMicroprogramsViewToo()
        {
            OctobusND5000Station station = NewWiredStation(out AccessModule access);
            station.HandleFrame(Frame(C | K, 1, 1), 1);
            Assert.That(access.AobFull, Is.EqualTo(1), "precondition: a word is staged");

            station.ResetStation();

            Assert.That(access.AobFull, Is.EqualTo(0),
                "AOBF left standing after a master clear - ACCP_READ would spin on a phantom word");
            Assert.That(access.AibFull, Is.EqualTo(0), "AIBF left standing after a master clear");
            Assert.That(access.Atrap, Is.EqualTo(0), "ATRAP left standing after a master clear");
        }

        [Test]
        public void WithNoAccessModule_TheStationStillWorks()
        {
            // The detached path must keep behaving: functional and unit-test setups have
            // no CpuND5000UC, and the two-bit AFLAG form is all they have.
            OctobusND5000Station station = new OctobusND5000Station();
            station.EnableKicks();

            Assert.That(station.MicroReadAFlags(), Is.EqualTo(0));

            station.HandleFrame(Frame(C | K, 1, 1), 1);
            Assert.That(station.MicroReadAFlags() & (1 << AobfBit), Is.Not.EqualTo(0));

            station.MicroReadAob();
            Assert.That(station.MicroReadAFlags(), Is.EqualTo(0));
        }
    }
}
