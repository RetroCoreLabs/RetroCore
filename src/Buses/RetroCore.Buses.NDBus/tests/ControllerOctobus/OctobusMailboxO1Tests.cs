//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: OctobusMailboxO1Tests.cs
// PURPOSE: O1 - the octobus/SAMSON mailbox doorbell. The test code replays the
//          carved ND-100 producer (SINTRAN) exactly; the station + shared
//          servicer play the ND-5000 microcode:
//            ITO500XQ  - link the message into the X5BEX ex-queue chain
//            ITOFIFOQ  - insert into the X5FIF ring at X5FYL, advance mod X5MXF
//            ACT51     - X5ACT := 0 (idle-wakeup doorbell, NO kick)
//            XKICK500  - kick 1 = the PREEMPT path only
//          Servicer answer = N5STA + ring insert under X5SEM + GIVEINT frame
//          from the captured 5OMDNO (never hardcoded).
//
// Sources: ND500-MICROCODE-INTEGRATION-ARCHITECTURE-2026-07-16.md §7.2/Phase O1,
//   CARVE-ANSWER-ND5000-ACTIVATION-WORKFLAG.md [NPL-V],
//   MAILBOX-MICROCODE-PSEUDOCODE.md §3.1a/§3.1b [V microcode],
//   CARVE-ANSWER-SYSPAR-LSYSPAR-DISAMBIGUATION.md (5OMDNO).
// ============================================================================

using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using NUnit.Framework;
using OctobusCommandCode = RetroCore.Buses.NDBus.NDBusOctobus.OctobusCommandCode;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
	[TestFixture]
	public class OctobusMailboxO1Tests
	{
		private const ushort C = 0x8000;   // Control bit
		private const ushort K = 0x0040;   // Kick bit
		private const ushort M = 0x0020;   // Multibyte bit
		private const ushort S = 0x0010;   // Start bit

		private static ushort Frame(ushort flags, byte station, byte info)
			=> (ushort)(flags | ((station & 0x3F) << 8) | info);

		// MPM layout for the tests (full physical byte addresses, one RAM = the
		// 13B one-backing-array rule):
		private const uint MPM_BASE = 0x00420000;
		private const uint MPM_SIZE = 0x40000;               // 256KB is plenty
		private const uint HEADER = MPM_BASE;                 // X500DF header, stride slot 0
		private const uint EXT1 = MPM_BASE + 256;             // CPU 1 extension block (stride 200B words)
		private const uint RING = MPM_BASE + 0x800;           // X5FIF ring storage
		private const uint MSG = MPM_BASE + 0x1000;           // message block
		private const ushort RING_SLOTS = 8;                  // X5MXF

		private RAM ram;
		private OctobusND5000Station station;

		[SetUp]
		public void Setup()
		{
			ram = new RAM(MPM_BASE, MPM_SIZE, "test-mpm");
			station = new OctobusND5000Station();
			station.AttachSharedMemory(ram, MPM_BASE, MPM_SIZE);
			station.ConfigureMailbox(HEADER, cpuNumber: 1);
			InitMailboxStructures();
		}

		private void WriteWord(uint byteAddr, ushort value)
		{
			ram.Write(byteAddr, (byte)(value >> 8));
			ram.Write(byteAddr + 1, (byte)(value & 0xFF));
		}

		private ushort ReadWord(uint byteAddr)
			=> (ushort)((ram.Read(byteAddr) << 8) | ram.Read(byteAddr + 1));

		/// <summary>XMSINIT's picture [NPL-V]: header + CPU-1 block initialized.</summary>
		private void InitMailboxStructures()
		{
			// Global header: X5SEM@0 free, X5HEN@3 = 0, X5FYL@4 = 0, X5MXF@5,
			// X5FIF@6-7 = ring base as a WINDOW-RELATIVE BYTE offset (the SAME convention
			// as X5BEX/LINK, NOT a word address). Microcode-verified: SYS_DATAF @025636
			// copies header word6 into srf[0o2002] (FIFOB) with NO shift, and GIVEINT uses
			// it DIRECTLY as a byte address (slot = ringbase + fill*4). The earlier "RING>>1"
			// word-address form only worked because the servicer's (now removed) hardcoded
			// <<1 cancelled it. [MICRO-5800-B30 025636 + MAILBOX-MICROCODE-PSEUDOCODE.md 3.1b]
			WriteWord(HEADER + 0 * 2, 0);
			WriteWord(HEADER + 3 * 2, 0);
			WriteWord(HEADER + 4 * 2, 0);
			WriteWord(HEADER + 5 * 2, RING_SLOTS);
			uint ringByteOffset = RING - MPM_BASE;
			WriteWord(HEADER + 6 * 2, (ushort)(ringByteOffset >> 16));
			WriteWord(HEADER + 7 * 2, (ushort)(ringByteOffset & 0xFFFF));

			// CPU 1 extension block: X5BEX@0-1 = -1 (empty chain), X5ACT@5 = -1
			// (nothing pending), X5PRO@6 = -1 (idle) - XMSINIT values [NPL-V].
			WriteWord(EXT1 + 0, 0xFFFF);
			WriteWord(EXT1 + 2, 0xFFFF);
			WriteWord(EXT1 + 5 * 2, 0xFFFF);
			WriteWord(EXT1 + 6 * 2, 0xFFFF);
		}

		/// <summary>Build a message block addressed to the ND-500 (LINK = -1).</summary>
		private void BuildMessage(ushort micfu)
			=> BuildMessage(micfu, (ushort)N5MessageStatus.ToNd500);

		/// <summary>
		/// Build a message block (LINK = -1) with an explicit <c>N5STA</c>, so the chain walk's
		/// status gate can be exercised with states it must REFUSE as well as the one it accepts.
		/// </summary>
		/// <param name="micfu">
		/// Function code for the message's <c>MICFU</c> field.
		/// </param>
		/// <param name="n5sta">
		/// Status for the message's <c>N5STA</c> field.
		/// </param>
		private void BuildMessage(ushort micfu, ushort n5sta)
		{
			WriteWord(MSG + 0, 0xFFFF); // LINK = -1
			WriteWord(MSG + 2, 0xFFFF);
			WriteWord(MSG + (uint)(N5MessageOffsets.N5STA * 2), n5sta);
			WriteWord(MSG + (uint)(N5MessageOffsets.X5CPU * 2), 1);
			WriteWord(MSG + (uint)(N5MessageOffsets.MICFU * 2), micfu);
		}

		/// <summary>
		/// Replay the carved SINTRAN activation [NPL-V]: ITO500XQ (chain head :=
		/// message word address) + ITOFIFOQ (ring insert + X5FYL advance). The
		/// X5ACT write / kick is the per-test variation point.
		/// </summary>
		private void ReplayActivationInserts()
		{
			// Octobus X5BEX/LINK = WINDOW-RELATIVE ND-500 D-space BYTE offset (not a full ND-100 word
			// address like the 3022/MAR). Live-verified 2026-07-21: SINTRAN writes X5BEX=0xBE30 ->
			// mailbox at mpmStart+0xBE30. So the chain-head value is (message byte addr - window base).
			uint msgWordAddr = MSG - MPM_BASE;

			// ITO500XQ: X5BEX := message (this message is the whole chain)
			WriteWord(EXT1 + 0, (ushort)(msgWordAddr >> 16));
			WriteWord(EXT1 + 2, (ushort)(msgWordAddr & 0xFFFF));

			// ITOFIFOQ: ring slot[X5FYL] := converted message pointer, advance
			ushort fyl = ReadWord(HEADER + 4 * 2);
			uint slot = RING + (uint)(fyl * 4);
			WriteWord(slot, (ushort)(msgWordAddr >> 16));
			WriteWord(slot + 2, (ushort)(msgWordAddr & 0xFFFF));
			WriteWord(HEADER + 4 * 2, (ushort)((fyl + 1) % RING_SLOTS));
		}

		private ushort MsgStatus() => (ushort)(ReadWord(MSG + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

		// ═══════════════════════════════════════════════════════
		// Idle-wakeup path: X5ACT poll, NO kick [NPL-V ACT51]
		// ═══════════════════════════════════════════════════════


		// ═══════════════════════════════════════════════════════
		// N5STA gate: the chain walk services ONLY MSGN500(1).
		// The ND-100-side swapper states SWPPI(6) / PSWWA(7) are NOT ND-500
		// lifecycle values and must be walked past untouched.
		// ═══════════════════════════════════════════════════════

		/// <summary>ND-100-side swapper state SWPPI - a message posted TO the swapper.</summary>
		private const ushort N5STA_SWPPING = 6;

		/// <summary>ND-100-side swapper state PSWWA - the swapper's own parked marker.</summary>
		private const ushort N5STA_PSWWAIT = 7;

		/// <summary>
		/// The octobus chain walk services a node only when its <c>N5STA</c> is
		/// <c>MSGN500(1)</c>, and leaves a node parked in an ND-100 swapper state untouched.
		/// </summary>
		/// <param name="n5sta">
		/// Status to seed into the node's <c>N5STA</c> field.
		/// </param>
		/// <param name="micfu">
		/// Function code to seed into the node's <c>MICFU</c> field.
		/// </param>
		/// <param name="expectServiced">
		/// True when the walk must answer the node, false when it must walk past it.
		/// </param>
		/// <remarks>
		/// <para><b>The hardware twin of this test</b></para>
		/// <c>MailboxIdleTests.MailboxScan_ServicesOnlyMsgn500Nodes</c> runs the REAL B30 control
		/// store and shows the microcode refusing the same nodes. This is the emulator side of
		/// that pair: our station must agree with the hardware, not merely be self-consistent.
		///
		/// <para><b>Why this is a correctness test and not a bug report</b></para>
		/// A live octobus run parks a <c>3SWMESS</c> at <c>SWPPING(6)</c> and stalls, which makes
		/// "our servicer ignores the swapper message" look like the defect. It is not - the real
		/// microcode ignores it too, because <c>SWPPI</c> is an ND-100-side state and the walk's
		/// gate is <c>N5STA == 1</c>. Anyone repairing the stall by making
		/// <c>MessageToSwapper</c> answer here must fail this test first. Evidence: standoffs
		/// 185-190 in <c>OCTOBUS-SWAPPER-STANDOFF-2026-08-28.md</c>.
		///
		/// <para><b>What stops a negative from passing vacuously</b></para>
		/// Every case drops the doorbell (<c>X5ACT := 0</c>), so "not serviced" can never be
		/// "no doorbell was rung" - which is exactly what
		/// <c>IdlePath_X5ActIdle_NothingHappens</c> shows a missing doorbell looks like. And
		/// every case asserts <c>X5ACT</c> came back re-armed to 1, which <c>IDLE_2</c> does
		/// BEFORE the walk, so the walk provably ran and then declined. The <c>MSGN500</c> case
		/// runs the same harness and must be answered, so a no-op station fails loudly instead of
		/// passing every row.
		/// </remarks>
		[TestCase((ushort)N5MessageStatus.ToNd500, (ushort)N5MicroFunction.ReadMicroVersion, true,
			TestName = "ChainWalk_MSGN500_is_serviced_positive_control")]
		[TestCase(N5STA_SWPPING, (ushort)N5MicroFunction.MessageToSwapper, false,
			TestName = "ChainWalk_SWPPING_with_3SWMESS_is_walked_past_the_measured_stall")]
		[TestCase(N5STA_SWPPING, (ushort)N5MicroFunction.ReadMicroVersion, false,
			TestName = "ChainWalk_SWPPING_wins_over_an_otherwise_serviceable_MICFU")]
		[TestCase(N5STA_PSWWAIT, (ushort)N5MicroFunction.MessageToSwapper, false,
			TestName = "ChainWalk_PSWWAIT_is_walked_past_too")]
		public void ChainWalk_ServicesOnlyMsgn500Nodes(ushort n5sta, ushort micfu, bool expectServiced)
		{
			BuildMessage(micfu, n5sta);
			ReplayActivationInserts();
			WriteWord(EXT1 + 5 * 2, 0); // ACT51: drop the doorbell in EVERY case

			bool serviced = station.ServiceMailbox();

			// THE GUARD THAT MAKES A NEGATIVE MEAN SOMETHING: IDLE_2 re-arms X5ACT to 1 before
			// the walk [V microcode 024722]. Seeing 1 here proves the walk RAN and then declined,
			// rather than never having been entered.
			Assert.That(ReadWord(EXT1 + 5 * 2), Is.EqualTo(1),
				"X5ACT must be re-armed to 1 - if it is still 0 the walk never started and this "
				+ "row says nothing about what the gate decides");

			if (expectServiced)
			{
				Assert.That(serviced, Is.True,
					"an MSGN500 node must be serviced - if this fails the harness is broken and "
					+ "the refusal rows prove nothing");
				Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer),
					"N5STA must be ANSWER(3)");
			}
			else
			{
				Assert.That(serviced, Is.False,
					"a node whose N5STA is an ND-100 swapper state must not be serviced");
				// Untouched, not merely unanswered - walked-past and consumed-then-unanswered
				// are different bugs and would need different fixes.
				Assert.That(MsgStatus(), Is.EqualTo(n5sta),
					"N5STA must be left exactly as posted");
				Assert.That(ReadWord(MSG + (uint)(N5MessageOffsets.MICFU * 2)), Is.EqualTo(micfu),
					"MICFU must be left exactly as posted");
			}
		}

		[Test]
		public void IdlePath_X5ActZero_ServicesMessage_WithoutAnyKick()
		{
			BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
			ReplayActivationInserts();
			WriteWord(EXT1 + 5 * 2, 0); // ACT51: X5ACT := 0 - the whole doorbell

			bool serviced = station.ServiceMailbox(); // one IDLE-poll iteration

			Assert.That(serviced, Is.True);
			Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer),
				"the message must be answered from the X5ACT poll alone - no kick was sent");
		}

		[Test]
		public void IdlePath_ReArmsX5ActToOne_BeforeConsuming()
		{
			BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
			ReplayActivationInserts();
			WriteWord(EXT1 + 5 * 2, 0);

			station.ServiceMailbox();

			Assert.That(ReadWord(EXT1 + 5 * 2), Is.EqualTo(1),
				"IDLE_2 re-arms the flag to 1 (nonzero) before the walk [V microcode 024722]");
		}

		[Test]
		public void IdlePath_X5ActIdle_NothingHappens()
		{
			// X5ACT = -1 (XMSINIT idle value): the poll must not touch anything.
			BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
			ReplayActivationInserts(); // inserts present but flag never dropped to 0

			bool serviced = station.ServiceMailbox();

			Assert.That(serviced, Is.False);
			Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.ToNd500),
				"no doorbell = no service (-1 means nothing pending)");
		}

		// ═══════════════════════════════════════════════════════
		// Answer side: ring insert under X5SEM + indices
		// ═══════════════════════════════════════════════════════

		[Test]
		public void Answer_AppendsMessageToRing_AdvancesX5Fyl_LeavesX5HenAndSemAlone()
		{
			BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
			ReplayActivationInserts();          // X5FYL: 0 -> 1 (activation insert)
			WriteWord(EXT1 + 5 * 2, 0);

			station.ServiceMailbox();

			// Octobus X5BEX/LINK = WINDOW-RELATIVE ND-500 D-space BYTE offset (not a full ND-100 word
			// address like the 3022/MAR). Live-verified 2026-07-21: SINTRAN writes X5BEX=0xBE30 ->
			// mailbox at mpmStart+0xBE30. So the chain-head value is (message byte addr - window base).
			uint msgWordAddr = MSG - MPM_BASE;
			Assert.That(ReadWord(HEADER + 4 * 2), Is.EqualTo(2),
				"GIVEINT appends the ANSWER notification: X5FYL 1 -> 2 [V 025436-37]");
			uint slot1 = RING + 4; // slot[1] = the answer insert
			uint slotValue = ((uint)ReadWord(slot1) << 16) | ReadWord(slot1 + 2);
			Assert.That(slotValue, Is.EqualTo(msgWordAddr),
				"the answer slot holds the answered message's word address");
			Assert.That(ReadWord(HEADER + 3 * 2), Is.EqualTo(0),
				"X5HEN is consumer-owned (XN500 retire scan) - the servicer never advances it");
			Assert.That(ReadWord(HEADER + 0), Is.EqualTo(0),
				"X5SEM must be released after the answer");
		}

		[Test]
		public void Answer_RingFull_SkipsInsert_StillAnswers()
		{
			BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
			ReplayActivationInserts();
			// Force ring-full for the ANSWER insert: fill+1 == head.
			WriteWord(HEADER + 3 * 2, 2); // X5HEN = 2 -> next fill (1+1=2) == head
			WriteWord(EXT1 + 5 * 2, 0);

			station.ServiceMailbox();

			Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer),
				"ring-full skips the insert but the answer still completes [V GIVEINT 025435 -> GIVEINT1]");
			Assert.That(ReadWord(HEADER + 4 * 2), Is.EqualTo(1), "X5FYL unchanged on full ring");
		}

		// ═══════════════════════════════════════════════════════
		// Preempt path: kick 1 walks WITHOUT touching X5ACT [V OCB_MES_K]
		// ═══════════════════════════════════════════════════════

		[Test]
		public void KickPath_Kick1_WalksQueue_LeavesX5ActUntouched()
		{
			BuildMessage((ushort)N5MicroFunction.CacheControl);
			ReplayActivationInserts();
			// X5ACT stays -1: the preempt scenario (target CPU busy, SINTRAN kicks)
			station.EnableKicks();

			station.HandleFrame(Frame(C | K, 1, 1), sourceStation: 1); // N100KICK = kick 1

			Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer),
				"kick 1 enters the walk directly, like OCB_MES_K -> ACTIVATE");
			Assert.That(ReadWord(EXT1 + 5 * 2), Is.EqualTo(0xFFFF),
				"the kick path does NOT touch the X5ACT flag [V 016424-425: no IDLE_2 on this path]");
		}

		// ═══════════════════════════════════════════════════════
		// CLRKICK: kick 3 = OCB_KICK03, the clear-function acknowledge
		// ═══════════════════════════════════════════════════════

		/// <summary>
		/// Kick 3 must execute the clear functions coded in X5CLR and acknowledge them, or
		/// SINTRAN's ST0PSYS wait loop (MP-P2-N500.NPL:3759) spins 1000 times on X5CLR and
		/// calls ERRFATAL. Before this handler existed, X5CLR kept the mask forever -
		/// measured on the live octobus harness as 0x003F after stop-system.
		///
		/// The three expected writes are NOT inferred: they are what the real B30 microcode
		/// does at OCB_KICK03 (CS 0o25522), observed by executing it in
		/// Nuget\RetroCore.CPU.Microcode.ND5000UC\tests\MailboxClrKickTests.cs:
		///   X5CCL := 1, X5PRO := -1, X5CLR := 0.
		/// </summary>
		[Test]
		public void KickPath_Kick3_ClrKick_AcknowledgesX5Clr_AndSetsX5CclAndX5Pro()
		{
			// 0o77 = the ST0PSYS mask: "Clear data tsb+cache+dump+forget process".
			WriteWord(EXT1 + 8 * 2, 0x003F);   // X5CLR  (word 0o10)
			WriteWord(EXT1 + 9 * 2, 0);        // X5CCL  (word 0o11)
			WriteWord(EXT1 + 6 * 2, 5);        // X5PRO  - a "process loaded" value, so -1 proves a write
			station.EnableKicks();

			station.HandleFrame(Frame(C | K, 1, 3), sourceStation: 1); // CLRKICK = kick 3

			Assert.That(ReadWord(EXT1 + 8 * 2), Is.EqualTo(0),
				"X5CLR must read 0 - ST0PSYS's wait loop exits only on zero, else ERRFATAL");
			Assert.That(ReadWord(EXT1 + 9 * 2), Is.EqualTo(1),
				"X5CCL := 1, the cache-clear counter [V microcode CS 025627]");
			Assert.That(ReadWord(EXT1 + 6 * 2), Is.EqualTo(0xFFFF),
				"X5PRO := -1 = ND-500 IDLE, the 'forget process' half of the mask [V CS 025421]");
		}

		/// <summary>
		/// The mask is RUNTIME data, not a constant: LMPCLR (MP-P2-N500.NPL:1222, commented
		/// "Clear-function; ND5000 only") takes SWPCLRMASK from the swapper's message at
		/// SWMSG + 5DP2. A handler that special-cases 0o77 would silently ignore every
		/// swapper-driven clear, so acknowledge any mask.
		/// </summary>
		[Test]
		public void KickPath_Kick3_AcknowledgesAnyMask_NotJust0o77()
		{
			WriteWord(EXT1 + 8 * 2, 0x8004);   // bit 15 set + one function bit
			station.EnableKicks();

			station.HandleFrame(Frame(C | K, 1, 3), sourceStation: 1);

			Assert.That(ReadWord(EXT1 + 8 * 2), Is.EqualTo(0),
				"any mask value must be acknowledged - LMPCLR's mask is runtime data");
		}

		/// <summary>
		/// Kick 6 must leave X5PRO = -1, or SINTRAN's TER51 (MP-P2-N500.NPL:2950) loops on
		/// GETC5PROC until its counter runs out and falls into TER52 ESPTIMOUT - i.e. every
		/// ND-500 terminate times out. X5PRO := -1 is what the real microcode leaves behind
		/// at OCB_KICK06 (CS 0o25561), asserted against the executed control store in
		/// MailboxClrKickTests.
		/// </summary>
		[Test]
		public void KickPath_Kick6_IdleKick_SetsX5ProIdle()
		{
			WriteWord(EXT1 + 6 * 2, 5);   // X5PRO = a "process loaded" value, so -1 proves a write
			station.EnableKicks();

			station.HandleFrame(Frame(C | K, 1, 6), sourceStation: 1); // IDLEKICK = kick 6

			Assert.That(ReadWord(EXT1 + 6 * 2), Is.EqualTo(0xFFFF),
				"X5PRO := -1 = ND-500 IDLE - the value TER51 polls for before giving up");
		}

		// ═══════════════════════════════════════════════════════
		// Full path: answer interrupt frame from the captured 5OMDNO
		// ═══════════════════════════════════════════════════════

		[Test]
		public void FullPath_AnswerSendsGiveintFrame_FromCaptured5Omdno()
		{
			// Build the whole bus: ND-100 card + fabric + SAMSON station registered
			// on the fabric (the station is normally created by AttachCpu; register
			// this one directly so the test controls its mailbox config).
			var octobus = new NDBusOctobus(thumbwheel: 0);
			var fullStation = station;
			octobus.RegisterStation(fullStation);
			fullStation.AttachFabric(octobus.Fabric);

			fullStation.AttachSharedMemory(ram, MPM_BASE, MPM_SIZE);
			fullStation.ConfigureMailbox(HEADER, cpuNumber: 1);
			InitMailboxStructures();

			// CON5IDENT replay, the LIVE message shape (ND5000UC run675: IN omd=8
			// [08 07 0E 01 08 00 00 00 00] = srcOMD, count 7, command byte, then
			// THREE words): word 1 = N100IDENT<<8 | 5OMDNO = 0x0108. The GIVEINT
			// word is (S5 & 037400) | 100001 with no shift (raw 025440/025441), so
			// the STATION byte of word 1 (the ident, 1) lands in frame bits 13-8 =
			// 0x8101, the value observed on the live machine.
			fullStation.HandleFrame(Frame(C | M | S, 1, 3), 1);
			fullStation.HandleFrame(Frame(0, 1, 1), 1);
			fullStation.HandleFrame(Frame(0, 1, 7), 1);
			fullStation.HandleFrame(Frame(0, 1, (byte)OctobusCommandCode.SystemParameter), 1);
			fullStation.HandleFrame(Frame(0, 1, 0x01), 1); // word 1 hi = N100IDENT = the ND-100's station
			fullStation.HandleFrame(Frame(0, 1, 0x08), 1); // word 1 lo = 5OMDNO = 10B (the receive OMD)
			fullStation.HandleFrame(Frame(0, 1, 0x00), 1); // word 2
			fullStation.HandleFrame(Frame(0, 1, 0x00), 1);
			fullStation.HandleFrame(Frame(0, 1, 0x00), 1); // word 3
			fullStation.HandleFrame(Frame(0, 1, 0x00), 1);
			fullStation.HandleFrame(Frame(C | M, 1, 3), 1); // EOMB
			Assert.That(fullStation.LSysparWord1, Is.EqualTo(0x0108), "precondition: word 1 = ident<<8 | 5OMDNO captured");

			// The station now answers the CMSYSPAR with a multibyte alive-ACK (carve:
			// sets CPUAVAILABLE.5ALIVE). It rides the inbound-latency queue, so drain it
			// from the card FIFO here - otherwise it sits ahead of the GIVEINT answer
			// frame this test reads below. Pump+drain until a settle window is idle.
			for (int idle = 0; idle < 200; )
			{
				if ((octobus.Read(2) & 0x0008) != 0) { octobus.Read(0); idle = 0; }
				else { octobus.Clock(); idle++; }
			}

			BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
			ReplayActivationInsertsInto(fullStation);
			WriteWord(EXT1 + 5 * 2, 0);

			bool serviced = fullStation.ServiceMailbox();

			Assert.That(serviced, Is.True);
			// The GIVEINT word = (0x0108 & 0x3F00) | 0x8001 = 0x8101 = 100401B -
			// EXACTLY the live-observed answer doorbell [V raw GIVEINT1 words
			// 025440/025441: AND 0x3F00, OR 0x8001, no shift]. It lands in the ND-100 card's receive
			// FIFO (level-13 ident 40B, the XN500 drain doorbell). The fabric
			// rewrites dest -> source (bits 13-8), so assert the C bit + payload
			// bits and ignore the station field.
			// The GIVEINT frame now reaches the card with bus/ACCP latency
			// (NDBusOctobus._inboundDelay) - pump the device clock until it lands.
			for (int i = 0; i < 400 && (octobus.Read(2) & 0x0008) == 0; i++) octobus.Clock();
			ushort received = octobus.Read(0); // receive-FIFO read register
			Assert.That(received & 0x8000, Is.EqualTo(0x8000), "C bit set on the interrupt frame");
			Assert.That(received & 0x00FF, Is.EqualTo(0x0001),
				"payload low bits of 100401B - the 5OMDNO-derived interrupt word");
		}

		/// <summary>Same activation replay against a specific station's structures.</summary>
		private void ReplayActivationInsertsInto(OctobusND5000Station st)
		{
			ReplayActivationInserts();
		}

		// ═══════════════════════════════════════════════════════
		// R1b: threaded doorbell (kick -> pending flag + wake; drain on
		// the consumer thread) vs the inline O1 mode
		// ═══════════════════════════════════════════════════════

		[Test]
		public void ThreadedDoorbell_KickOnlySignals_DrainWalksOnConsumerThread()
		{
			BuildMessage((ushort)N5MicroFunction.CacheControl);
			ReplayActivationInserts();
			station.EnableKicks();

			int signals = 0;
			station.MailboxDoorbell += () => System.Threading.Interlocked.Increment(ref signals);

			station.HandleFrame(Frame(C | K, 1, 1), sourceStation: 1); // kick 1

			Assert.That(signals, Is.EqualTo(1), "the kick fires the wake signal");
			Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.ToNd500),
				"with a threaded consumer registered, the kick must NOT walk inline " +
				"(single-threaded-servicer contract)");

			bool any = station.DrainDoorbells(); // the consumer (CPU) thread's drain

			Assert.That(any, Is.True);
			Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer),
				"the drain performs the walk on the calling thread");
		}

		[Test]
		public void DrainDoorbells_NothingPending_IdleFlag_ReturnsFalse()
		{
			// No kick pending, X5ACT = -1 (idle): a drain must be a no-op.
			Assert.That(station.DrainDoorbells(), Is.False);
		}

		[Test]
		public void DrainDoorbells_AlsoRunsTheIdlePoll()
		{
			// The ACT51 idle path through the drain: no kick at all, only X5ACT=0.
			BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
			ReplayActivationInserts();
			WriteWord(EXT1 + 5 * 2, 0);
			station.MailboxDoorbell += () => { }; // threaded mode

			Assert.That(station.DrainDoorbells(), Is.True);
			Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer),
				"DrainDoorbells includes one X5ACT idle-poll iteration");
		}

		[Test]
		public void FullThreadedPath_KickWakesParkedCpuThread_WalkRunsOnCpuThread()
		{
			// The complete R1b shape: a PARKED CpuND500 run thread, the station's
			// doorbell wakes it, and the park hook drains the mailbox ON the CPU
			// thread. The CPU never executes instructions here (it stays stopped)
			// - the mailbox service alone must happen.
			// (old: a bus adapter around the old plain memory class with 64 KB of RAM. The bus
			// builder makes the same here: one bus with 64 KB of RAM and nothing else on it.)
			var bus = new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, 64 * 1024 - 1, "RAM").Build();
			var cpu = new RetroCore.CPU.ND500.CpuND500(new RetroCore.CPU.ND500.Registers(), bus);

			BuildMessage((ushort)N5MicroFunction.CacheControl);
			ReplayActivationInserts();
			station.EnableKicks();

			cpu.SetStopMode(RetroCore.CPU.Base.StopMode.HALT); // parked
			cpu.OnRunThreadPark = () => station.DrainDoorbells();
			station.MailboxDoorbell += cpu.WakeRunThread;
			cpu.StartRunThread("r1b-test-cpu");
			try
			{
				station.HandleFrame(Frame(C | K, 1, 1), sourceStation: 1); // kick 1

				bool answered = false;
				for (int i = 0; i < 200 && !answered; i++)
				{
					System.Threading.Thread.Sleep(10);
					answered = MsgStatus() == (ushort)N5MessageStatus.Answer;
				}
				Assert.That(answered, Is.True,
					"kick -> wake -> park-hook drain services the mailbox on the CPU thread");
			}
			finally
			{
				cpu.OnRunThreadPark = null;
				cpu.StopRunThread();
			}
		}

		[Test]
		public void AttachRealCpu_OneCallWiring_KickServicesMailboxOnCpuThread()
		{
			// R2: the production wiring helper must reproduce the manual wiring
			// of FullThreadedPath_* exactly - AttachCpu + bridge + doorbell ->
			// wake + park-hook -> drain + thread started PARKED (WAIT = IDLE).
			// (old: a bus adapter around the old plain memory class with 64 KB of RAM. The bus
			// builder makes the same here: one bus with 64 KB of RAM and nothing else on it.)
			var bus = new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, 64 * 1024 - 1, "RAM").Build();
			var cpu = new RetroCore.CPU.ND500.CpuND500(new RetroCore.CPU.ND500.Registers(), bus);

			BuildMessage((ushort)N5MicroFunction.CacheControl);
			ReplayActivationInserts();
			station.EnableKicks();

			var bridge = station.AttachRealCpu(cpu);
			try
			{
				Assert.That(cpu.RunThreadActive, Is.True, "run thread started");
				Assert.That(station.Servicer.ProcessHost, Is.SameAs(bridge), "bridge wired to servicer");
				Assert.That(cpu.MonitorCallSink, Is.SameAs(bridge), "MON sink wired (emulated MON layer disabled)");
				Assert.That(cpu.TrapSink, Is.SameAs(bridge), "trap sink wired");

				station.HandleFrame(Frame(C | K, 1, 1), sourceStation: 1); // kick 1

				bool answered = false;
				for (int i = 0; i < 200 && !answered; i++)
				{
					System.Threading.Thread.Sleep(10);
					answered = MsgStatus() == (ushort)N5MessageStatus.Answer;
				}
				Assert.That(answered, Is.True,
					"one-call wiring: kick -> wake -> park-hook drain services the mailbox");
			}
			finally
			{
				bridge.Detach();
				cpu.OnRunThreadPark = null;
				cpu.StopRunThread();
			}
		}
	}
}
