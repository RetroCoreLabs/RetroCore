//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
	/// <summary>
	/// CHAIN's zero-link / negative-level trap, and the trap TIMING CLASS that decides where RETT
	/// resumes.
	///
	/// Both were wrong in the same way the C emulator was, and together they hung LED forever inside
	/// its own trap handler ("TRAP. Trap no: 42B") while it walked a possibly-EMPTY linked list with
	/// a huge level count:
	///
	///   1. CHAIN raised IOS (Illegal Operand SPECIFIER, bit 34, non-ignorable) on a zero link.
	///      ND-05.009.4 section 15.7 says it is an ILLEGAL OPERAND VALUE condition - IOV, bit 16,
	///      IGNORABLE - and that the instruction COMPLETES: "Wn will contain the last element in the
	///      link (pointing to a zero location) and the K flag is set". Since 2026-12-31 a zero link
	///      raises nothing at all, as in both microprograms; IOV is for a negative level count.
	///   2. The trap frame's arg2 (B+24, what RETT returns to) was always the trapping P. For
	///      AFTER-class traps (Table 10) the instruction completed, so arg2 must be the NEXT
	///      instruction - otherwise a handler that RETTs re-executes the trapping instruction
	///      forever.
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Traps")]
	public class TestND500_ChainTrapTiming : ND500InstructionTestBase
	{
		/// <summary>ST bit 16 - Illegal Operand Value (ignorable, After-class).</summary>
		private const ulong ST_BIT_IOV = 1UL << 16;
		/// <summary>ST bit 34 - Illegal Operand Specifier (non-ignorable, During-class).</summary>
		private const ulong ST_BIT_IOS = 1UL << 34;

		/// <summary>Length in bytes of the CHAIN encoding used below.</summary>
		private const uint CHAIN_LENGTH = 7;

		/// <summary>
		/// Assemble "W1 CHAIN B.100, B.200, B.300".
		/// </summary>
		/// <remarks>
		/// Byte-for-byte the encoding used by the CALL_chain.json corpus case of the same name:
		/// FD 6C is W1 CHAIN; 0x59 and 0x72 are B-relative word-scaled operands (0x40 | offset/4,
		/// so 0x59 = B+100 and 0x72 = B+200); 0xC2 introduces a B-relative operand with a 16-bit
		/// byte offset, here 0x012C = B+300.
		///
		/// Operand roles (section 15.7): operand 0 contributes its EFFECTIVE ADDRESS (the chain
		/// start, like LADDR), operand 1 is the link offset VALUE, operand 2 is the level count.
		/// </remarks>
		private static byte[] AssembleChain()
		{
			return new byte[] { 0xFD, 0x6C, 0x59, 0x72, 0xC2, 0x01, 0x2C };
		}

		/// <summary>Set B and fill in the CHAIN operand values the encoding points at.</summary>
		/// <param name="linkOffset">Value placed at B+200 - the link offset.</param>
		/// <param name="levels">Value placed at B+300 - the level count.</param>
		private void SetupChainOperands(uint linkOffset, uint levels)
		{
			regs.B = TEST_DATA_ADDRESS;
			WriteWord(TEST_DATA_ADDRESS + 200, linkOffset);
			WriteWord(TEST_DATA_ADDRESS + 300, levels);
		}

		/// <summary>
		/// A zero link terminates CHAIN with the results COMMITTED - Wn holds the last element and K
		/// is set - and raises neither IOV nor IOS.
		/// </summary>
		/// <remarks>
		/// 15.7 says that a zero link also causes an illegal operand value trap condition. Both microprograms leave IOV off
		/// (ND-5000 words 010435B and 010440B), and they go before the manual's text. Execution simply
		/// continues with K set. That is precisely what a program walking a possibly-empty list with
		/// a huge level count relies on. IOV is not enabled here: its bit would stay in the status register if it came.
		/// </remarks>
		[Test]
		public void Chain_ZeroLink_SetsK_AndCommitsResults()
		{
			SetupChainOperands(linkOffset: 0, levels: 1);

			// Chain start = B+100. Its link word is at (B+100)+offset = B+100, and it is ZERO.
			uint chainStart = TEST_DATA_ADDRESS + 100;
			WriteWord(chainStart, 0);

			regs.OTE1 = 0;   // IOV not enabled - its bit stays in ST
			regs.OTE2 = 0;

			WriteInstruction(TEST_CODE_ADDRESS, AssembleChain());
			ExecuteInstruction(TEST_CODE_ADDRESS);

			ulong st = regs.ST.ReadBits();

			Assert.That((st & ST_BIT_IOV), Is.EqualTo(0UL), "Only a negative level count sets IOV (bit 16)");
			Assert.That((st & ST_BIT_IOS), Is.EqualTo(0UL),
				"A zero link must NOT raise IOS (bit 34) - the operand specifier is legal, only its value is not");
			Assert.That(regs.ST.K, Is.True,
				"Section 15.7: the K flag is set when the chain terminates on a zero link");
			Assert.That(regs.I1, Is.EqualTo(chainStart),
				"Wn must hold the LAST element in the link (the one pointing at the zero location)");
			Assert.That((cpu.StopMode & RetroCore.CPU.Base.StopMode.CRASHED), Is.EqualTo((RetroCore.CPU.Base.StopMode)0),
				"A zero link must not stop the CPU");
		}

		/// <summary>
		/// A negative level count is the same ILLEGAL OPERAND VALUE condition - IOV, not IOS.
		/// </summary>
		[Test]
		public void Chain_NegativeLevelCount_RaisesIOV()
		{
			SetupChainOperands(linkOffset: 0, levels: 0xFFFFFFFF);   // -1

			regs.OTE1 = 0;
			regs.OTE2 = 0;

			WriteInstruction(TEST_CODE_ADDRESS, AssembleChain());
			ExecuteInstruction(TEST_CODE_ADDRESS);

			ulong st = regs.ST.ReadBits();

			Assert.That((st & ST_BIT_IOV), Is.EqualTo(ST_BIT_IOV), "A negative level count must raise IOV (bit 16)");
			Assert.That((st & ST_BIT_IOS), Is.EqualTo(0UL), "A negative level count must NOT raise IOS (bit 34)");
			Assert.That((cpu.StopMode & RetroCore.CPU.Base.StopMode.CRASHED), Is.EqualTo((RetroCore.CPU.Base.StopMode)0),
				"An ignorable trap with no handler must not stop the CPU");
		}

		/// <summary>
		/// A chain that reaches its level without hitting a zero link raises nothing and leaves K
		/// clear.
		/// </summary>
		[Test]
		public void Chain_FollowsLink_NoTrap_AndClearsK()
		{
			SetupChainOperands(linkOffset: 0, levels: 1);

			uint chainStart = TEST_DATA_ADDRESS + 100;
			uint nextElement = TEST_DATA_ADDRESS + 500;
			WriteWord(chainStart, nextElement);   // a real, non-zero link

			regs.OTE1 = 0;
			regs.OTE2 = 0;

			WriteInstruction(TEST_CODE_ADDRESS, AssembleChain());
			ExecuteInstruction(TEST_CODE_ADDRESS);

			ulong st = regs.ST.ReadBits();

			Assert.That((st & ST_BIT_IOV), Is.EqualTo(0UL), "A successful traversal must not raise IOV");
			Assert.That(regs.ST.K, Is.False, "A successful traversal must clear K");
			Assert.That(regs.I1, Is.EqualTo(nextElement), "Wn must hold the element the link pointed at");
		}

		/// <summary>
		/// The trap frame written by ENTT must distinguish arg1 (Trapping P) from arg2 (resume P):
		/// IOV is an AFTER-class trap, so the CHAIN completed and arg2 is the NEXT instruction.
		/// </summary>
		/// <remarks>
		/// This is the half that hung LED. With arg2 = arg1, the handler's RETT lands back on the
		/// same CHAIN, which traps again - forever. ND-05.009.4 page 79 and Table 10 (page 80).
		/// </remarks>
		[Test]
		public void Entt_AfterClassTrap_ResumePcIsNextInstruction()
		{
			SetupChainOperands(linkOffset: 0, levels: 0xFFFFFFFF);   // a negative level count -> IOV

			// Trap handler area: THA holds the 64-entry start-address vector, and ENTT builds the
			// trap frame at THA + 256.
			const uint THA = 0x40000;
			const uint HANDLER = 0x50000;
			regs.THA = THA;

			// Vector slot for trap 16 (IOV) -> handler.
			WriteWord(THA + 16 * 4, HANDLER);

			// The handler must START with ENTT (opcode 0xBC) or the dispatcher rejects it.
			// ENTT takes two constant operands: local data size and total stack demand.
			WriteInstruction(HANDLER, new byte[]
			{
				0xBC,                              // ENTT
				0xCF, 0x00, 0x00, 0x00, 0x40,      // operand 1: local data size = 0x40
				0xCF, 0x00, 0x00, 0x01, 0x00       // operand 2: total stack demand = 0x100
			});

			// Enable OTE bit 16 so the ignorable IOV actually dispatches to the handler.
			regs.OTE1 = 1u << 16;
			regs.OTE2 = 0;

			WriteInstruction(TEST_CODE_ADDRESS, AssembleChain());

			// Run the CHAIN (which traps and jumps to the handler) and then the handler's ENTT.
			ExecuteInstruction(TEST_CODE_ADDRESS);
			Assert.That(regs.PC, Is.EqualTo(HANDLER),
				"An enabled IOV must dispatch to the THA[16] handler");
			ExecuteInstruction(HANDLER);

			uint frameBase = THA + 256;
			uint arg1TrappingP = ReadWord(frameBase + 20);
			uint arg2ResumeP = ReadWord(frameBase + 24);

			Assert.That(arg1TrappingP, Is.EqualTo(TEST_CODE_ADDRESS),
				"arg1 (B+20) is the Trapping P - the address of the CHAIN that trapped");
			Assert.That(arg2ResumeP, Is.EqualTo(TEST_CODE_ADDRESS + CHAIN_LENGTH),
				"arg2 (B+24) is the resume P - for an AFTER-class trap the instruction COMPLETED, so RETT must return to the NEXT instruction");
			Assert.That(arg2ResumeP, Is.Not.EqualTo(arg1TrappingP),
				"arg2 must NOT equal arg1 for an After-class trap - that is the infinite handler loop that hung LED");
		}
	}
}
