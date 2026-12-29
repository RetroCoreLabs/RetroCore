//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Sintran;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// Regression coverage for the audit fixes around a file CONNECTED AS A SEGMENT
	/// (MON 412B FSCNT / 413B FSCDNT) - the most damaging class the audit found.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Once a file is mapped as a segment, the program's writes go to the segment's pages, not
	/// through the file handle. Two bugs came out of that:
	/// </para>
	/// <list type="bullet">
	/// <item><description>
	/// 117B RFILE and 120B WFILE would happily do block I/O on the file handle WHILE the mapping was
	/// live, so the file and the segment held different data and the last writer won at random.
	/// </description></item>
	/// <item><description>
	/// 413B FSCDNT tore the mapping down without writing the segment's pages back, so everything the
	/// program had written through the mapping was thrown away - silently, and reported as success.
	/// </description></item>
	/// </list>
	/// <para>
	/// These tests use a REAL file in a temp directory and the real segment machinery
	/// (<c>CpuND500.ConnectFileAsSegment</c>), because both bugs live in the interaction, not in any
	/// single handler.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("MonitorCalls")]
	public class TestMON_SegmentMappedFiles
	{
		private CpuND500 _cpu;
		private RetroCore.SystemBus.SystemBus _systemBus;
		private RetroCore.SystemBus.SystemBus _mem;
		private string _tempRoot;

		private const uint CODE_START = 0x1000;
		private const uint DATA_START = 0x2000;
		private const uint PARAM_0 = 0x2200;
		private const uint PARAM_1 = 0x2204;
		private const uint PARAM_2 = 0x2208;
		private const uint PARAM_3 = 0x220C;
		private const uint PARAM_4 = 0x2210;
		private const uint NAME_DESC = 0x2240;   // {length, pointer} for the file name
		private const uint TYPE_DESC = 0x2248;   // {length, pointer} for the file type
		private const uint NAME_TEXT = 0x2300;
		private const uint TYPE_TEXT = 0x2320;
		private const uint IO_BUFFER = 0x2400;
		private const uint PST_BASE = 0x110000;
		private const uint DITBASE = 0x100000;

		private const uint SEGMENT_31_BASE = 0xF8000000;

		private const uint MON_OPEN = SEGMENT_31_BASE + 40;     // 50B
		private const uint MON_RFILE = SEGMENT_31_BASE + 79;    // 117B
		private const uint MON_WFILE = SEGMENT_31_BASE + 80;    // 120B
		private const uint MON_FSCNT = SEGMENT_31_BASE + 266;   // 412B
		private const uint MON_FSCDNT = SEGMENT_31_BASE + 267;  // 413B

		/// <summary>Decimal 124 = 174B "Illegal parameter".</summary>
		private const uint ERR_ILLEGAL_PARAMETER = 124;

		/// <summary>Access code 2 = random read/write, which creates the file if it is missing.</summary>
		private const uint ACCESS_RANDOM_READ_WRITE = 2;

		/// <summary>AccessType 0 = "file contains initial data" - a HINT, not a permission.</summary>
		private const uint ACCESS_TYPE_HAS_DATA = 0;

		/// <summary>The logical segment number the file gets mapped onto. Must be in range 0..31 (a
		/// domain has 32 segments); the test also uses LOG_SEGMENT+1, so keep it below 31. Was 40
		/// (out of range) but MON 412B FSCNT now rejects segment>31 to match the C allocator
		/// (task #52 segment-range).</summary>
		private const uint LOG_SEGMENT = 20;

		private MonUnimplBehavior _savedBehavior;

		[SetUp]
		public void Setup()
		{
			_mem = TestMemory.Create(16 * 1024 * 1024);
			_systemBus = _mem;
			_mem.SetEndian(Endian.BigEndian);

			_cpu = new CpuND500(new Registers(), _systemBus);

			_savedBehavior = SintranEmulation.UnimplBehavior;
			SintranEmulation.UnimplBehavior = MonUnimplBehavior.Continue;

			// A private directory per test, so nothing here can touch a real SINTRAN user area and
			// two tests cannot fight over the same file.
			_tempRoot = Path.Combine(Path.GetTempPath(), "RetroCoreMonSegTest_" + TestContext.CurrentContext.Test.ID);

			// Put the file exactly where MON 50B will look for it, by asking the SAME translator the
			// handler uses (SintranPath maps "SEGTEST" + "DATA" to <base>\<user>\SEGTEST.DATA).
			// Do NOT hand-build that path: SintranPath.CurrentUser is STATIC and another fixture can
			// leave it set to something else, and then the file sits where nobody looks.
			// (Since 29 December 2026 the user belongs to one processor and starts as GUEST.)
			//
			// Pre-created with content because AccessType 0 at connect time means "file contains
			// initial data" - an empty file would be a different case from the one under test.
			string hostPath = SintranPath.TranslateToHost("SEGTEST", "DATA", _tempRoot, SintranPath.DefaultUser);
			SintranPath.EnsureParentDirectory(hostPath);
			File.WriteAllBytes(hostPath, new byte[2048]);

			if (_cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.FileBaseDirectory = _tempRoot;
			}

			SetupMMUForSintran();
		}

		[TearDown]
		public void TearDown()
		{
			SintranEmulation.UnimplBehavior = _savedBehavior;

			_cpu = null;
			_systemBus = null;
			_mem = null;

			// Best effort - a locked file must not fail the test that already made its point.
			try
			{
				if (_tempRoot != null && Directory.Exists(_tempRoot))
				{
					Directory.Delete(_tempRoot, true);
				}
			}
			catch (IOException)
			{
			}
		}

		private void SetupMMUForSintran()
		{
			_cpu.regs.DITBASE = DITBASE;
			_cpu.regs.PSTP = PST_BASE;
			_cpu.regs.CAD = 0;
			_cpu.regs.CED = 0;

			ushort pc31_indirect = 0x8000 | (0 << 5) | 31;
			_cpu.SetProgramCapability(0, 31, pc31_indirect);

			ushort pc0_direct = 1;
			_cpu.SetProgramCapability(0, 0, pc0_direct);

			ushort dc0_direct = 0x8000 | 2;
			_cpu.SetDataCapability(0, 0, dc0_direct);

			_mem.WriteMemory32(PST_BASE + 1 * 4, (0u << 30) | (CODE_START >> 11));
			_mem.WriteMemory32(PST_BASE + 2 * 4, (0u << 30) | (DATA_START >> 11));
		}

		/// <summary>
		/// Assemble a CALLG whose argument operands are ABSOLUTE (0xC4) memory operands.
		/// </summary>
		private byte[] AssembleCallg(uint targetAddress, params uint[] argAddresses)
		{
			List<byte> bytes = new List<byte>();

			bytes.Add(0xB5);   // CALLG

			bytes.Add(0xCF);   // target as 32-bit constant
			bytes.Add((byte)((targetAddress >> 24) & 0xFF));
			bytes.Add((byte)((targetAddress >> 16) & 0xFF));
			bytes.Add((byte)((targetAddress >> 8) & 0xFF));
			bytes.Add((byte)(targetAddress & 0xFF));

			bytes.Add((byte)argAddresses.Length);

			for (int i = 0; i < argAddresses.Length; i++)
			{
				uint addr = argAddresses[i];
				bytes.Add(0xC4);
				bytes.Add((byte)((addr >> 24) & 0xFF));
				bytes.Add((byte)((addr >> 16) & 0xFF));
				bytes.Add((byte)((addr >> 8) & 0xFF));
				bytes.Add((byte)(addr & 0xFF));
			}

			return bytes.ToArray();
		}

		private void WriteBytes(uint address, byte[] bytes)
		{
			for (int i = 0; i < bytes.Length; i++)
			{
				_mem.WriteMemory(address + (uint)i, bytes[i]);
			}
		}

		/// <summary>Write an ASCII string and a {length, pointer} descriptor pointing at it.</summary>
		private void WriteDescriptor(uint descAddress, uint textAddress, string text)
		{
			_mem.WriteMemory32(descAddress, (uint)text.Length);
			_mem.WriteMemory32(descAddress + 4, textAddress);
			for (int i = 0; i < text.Length; i++)
			{
				_mem.WriteMemory(textAddress + (uint)i, (byte)text[i]);
			}
		}

		/// <summary>Load the given CALLG blocks and execute exactly those calls.</summary>
		private void RunCalls(params byte[][] callgBlocks)
		{
			List<byte> program = new List<byte>();
			for (int i = 0; i < callgBlocks.Length; i++)
			{
				program.AddRange(callgBlocks[i]);
			}

			uint endAddress = CODE_START + (uint)program.Count;
			WriteBytes(CODE_START, program.ToArray());
			_cpu.regs.PC = CODE_START;
			_cpu.regs.P = CODE_START;

			int cycles = 0;
			const int maxCycles = 2000;
			while (_cpu.regs.PC < endAddress
				&& (_cpu.StopMode & (StopMode.CRASHED | StopMode.HALT)) == 0
				&& cycles < maxCycles)
			{
				_cpu.ExecuteOne();
				cycles++;
			}

			Assert.That(cycles, Is.LessThan(maxCycles),
				$"Calls did not complete after {maxCycles} cycles. PC=0x{_cpu.regs.PC:X8}");
			Assert.That((_cpu.StopMode & StopMode.CRASHED), Is.EqualTo((StopMode)0),
				"CPU crashed - a MON handler threw or trapped instead of returning a result");
		}

		/// <summary>
		/// Open a scratch file for random read/write and return its SINTRAN file number.
		/// </summary>
		/// <remarks>
		/// Access code 2 is open-or-create, so the file does not have to exist first. This is
		/// asserted rather than assumed: if the open fails, every later assertion in the test would
		/// be meaningless.
		/// </remarks>
		private uint OpenScratchFile()
		{
			WriteDescriptor(NAME_DESC, NAME_TEXT, "SEGTEST");
			WriteDescriptor(TYPE_DESC, TYPE_TEXT, "DATA");

			_mem.WriteMemory32(PARAM_0, 0);   // FileNo 0 = allocate one for me
			_mem.WriteMemory32(PARAM_1, ACCESS_RANDOM_READ_WRITE);

			RunCalls(AssembleCallg(MON_OPEN, PARAM_0, PARAM_1, NAME_DESC, TYPE_DESC));

			// Report the SINTRAN error code when this fails - "open failed" on its own sends you
			// hunting through three layers, and the code names the reason immediately.
			Assert.That(_cpu.regs.ST.K, Is.False,
				$"Setup failed: could not open the scratch file (SINTRAN error {_cpu.regs.I1} decimal), so nothing below would mean anything");

			return _mem.ReadMemory32(PARAM_0);
		}

		/// <summary>Connect an open file as a segment, asserting the connect actually worked.</summary>
		private void ConnectAsSegment(uint fileNo)
		{
			_mem.WriteMemory32(PARAM_2, fileNo);
			_mem.WriteMemory32(PARAM_3, LOG_SEGMENT);
			_mem.WriteMemory32(PARAM_4, ACCESS_TYPE_HAS_DATA);

			RunCalls(AssembleCallg(MON_FSCNT, PARAM_2, PARAM_3, PARAM_4));

			Assert.That(_cpu.regs.ST.K, Is.False,
				"Setup failed: MON 412B FSCNT could not connect the file as a segment");
		}

		// ─────────────────────────────────────────────────────────────
		// 412B must reject a segment number outside 0..31
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MON 412B FSCNT must REJECT an explicit logical segment number above 31. A domain has only
		/// 32 segments (the logical segment number is the top 5 bits of an address), and the C
		/// allocator rejects an out-of-range segment outright (alloc_backed_segment ->
		/// ERR_ILLEGAL_SEGMENT). C# used to accept it - this is the task #52 segment-range delta.
		/// </summary>
		[Test]
		public void FSCNT_RejectsSegmentAbove31()
		{
			uint fileNo = OpenScratchFile();

			_mem.WriteMemory32(PARAM_2, fileNo);
			_mem.WriteMemory32(PARAM_3, 40);   // 40 > 31 -> out of range (a domain has segments 0..31)
			_mem.WriteMemory32(PARAM_4, ACCESS_TYPE_HAS_DATA);

			RunCalls(AssembleCallg(MON_FSCNT, PARAM_2, PARAM_3, PARAM_4));

			Assert.That(_cpu.regs.ST.K, Is.True,
				"MON 412B FSCNT must REJECT an out-of-range segment number (40 > 31)");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_ILLEGAL_PARAMETER),
				"the rejection should report I1 = 124 (Illegal parameter), the closest Appendix A code");
		}

		// ─────────────────────────────────────────────────────────────
		// 117B / 120B must refuse block I/O while the mapping is live
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// WFILE on a file that is currently connected as a segment must be refused.
		/// </summary>
		/// <remarks>
		/// Writing through the file handle while the program is also writing through the segment
		/// leaves the two holding different data, and which one survives depends on the order things
		/// happen to be flushed. Refusing is the only safe answer.
		/// </remarks>
		[Test]
		public void WFILE_OnAFileMappedAsSegment_IsRefused()
		{
			uint fileNo = OpenScratchFile();
			ConnectAsSegment(fileNo);

			_mem.WriteMemory32(PARAM_0, fileNo);
			_mem.WriteMemory32(PARAM_1, 0);          // block number
			_mem.WriteMemory32(PARAM_2, IO_BUFFER);  // buffer
			_mem.WriteMemory32(PARAM_3, 4);          // count
			_mem.WriteMemory32(PARAM_4, 0);          // status / spare

			RunCalls(AssembleCallg(MON_WFILE, PARAM_0, PARAM_1, PARAM_2, PARAM_3, PARAM_4));

			Assert.That(_cpu.regs.ST.K, Is.True,
				"WFILE must REFUSE while the file is mapped - succeeding is how the file and the segment drift apart");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_ILLEGAL_PARAMETER),
				"Refusal must report 124 decimal (174B Illegal parameter)");
		}

		/// <summary>
		/// RFILE on a file that is currently connected as a segment must be refused.
		/// </summary>
		/// <remarks>
		/// The read side matters just as much: the file on disk does not yet hold what the program
		/// has written through the mapping, so a block read returns stale data that LOOKS valid.
		/// </remarks>
		[Test]
		public void RFILE_OnAFileMappedAsSegment_IsRefused()
		{
			uint fileNo = OpenScratchFile();
			ConnectAsSegment(fileNo);

			_mem.WriteMemory32(PARAM_0, fileNo);
			_mem.WriteMemory32(PARAM_1, 0);
			_mem.WriteMemory32(PARAM_2, IO_BUFFER);
			_mem.WriteMemory32(PARAM_3, 4);
			_mem.WriteMemory32(PARAM_4, 0);

			RunCalls(AssembleCallg(MON_RFILE, PARAM_0, PARAM_1, PARAM_2, PARAM_3, PARAM_4));

			Assert.That(_cpu.regs.ST.K, Is.True,
				"RFILE must REFUSE while the file is mapped - the file on disk is not the current data");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_ILLEGAL_PARAMETER),
				"Refusal must report 124 decimal (174B Illegal parameter)");
		}

		/// <summary>
		/// Once the mapping is torn down, block I/O on the file is allowed again.
		/// </summary>
		/// <remarks>
		/// Without this the refusal above could be satisfied by a handler that simply always fails.
		/// The refusal has to be tied to the MAPPING, not to the file.
		/// </remarks>
		[Test]
		public void WFILE_AfterDisconnect_IsNoLongerRefusedForBeingMapped()
		{
			uint fileNo = OpenScratchFile();
			ConnectAsSegment(fileNo);

			// Disconnect
			_mem.WriteMemory32(PARAM_2, fileNo);
			RunCalls(AssembleCallg(MON_FSCDNT, PARAM_2));

			Assert.That(_cpu.regs.ST.K, Is.False, "MON 413B FSCDNT must succeed on a mapped file");

			_mem.WriteMemory32(PARAM_0, fileNo);
			_mem.WriteMemory32(PARAM_1, 0);
			_mem.WriteMemory32(PARAM_2, IO_BUFFER);
			_mem.WriteMemory32(PARAM_3, 4);
			_mem.WriteMemory32(PARAM_4, 0);

			RunCalls(AssembleCallg(MON_WFILE, PARAM_0, PARAM_1, PARAM_2, PARAM_3, PARAM_4));

			Assert.That(_cpu.regs.I1, Is.Not.EqualTo(ERR_ILLEGAL_PARAMETER),
				"After disconnect the mapped-file refusal must no longer apply - the guard is about the MAPPING, not the file");
		}

		// ─────────────────────────────────────────────────────────────
		// 413B FSCDNT - disconnecting something that is not connected
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// Disconnecting a file that was never connected is an error, not a quiet success.
		/// </summary>
		/// <remarks>
		/// Reporting success here would tell a program its data had been written back when nothing
		/// of the sort happened.
		/// </remarks>
		[Test]
		public void FSCDNT_OnAFileThatIsNotMapped_IsRefused()
		{
			uint fileNo = OpenScratchFile();

			_mem.WriteMemory32(PARAM_2, fileNo);
			RunCalls(AssembleCallg(MON_FSCDNT, PARAM_2));

			Assert.That(_cpu.regs.ST.K, Is.True,
				"Disconnecting a file that is not connected must set K");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_ILLEGAL_PARAMETER),
				"Must report 124 decimal (174B Illegal parameter)");
		}

		/// <summary>
		/// Connecting the same file twice is refused.
		/// </summary>
		/// <remarks>
		/// The second connect would replace the bookkeeping for the first, orphaning the segment the
		/// program is already using.
		/// </remarks>
		[Test]
		public void FSCNT_OnAnAlreadyMappedFile_IsRefused()
		{
			uint fileNo = OpenScratchFile();
			ConnectAsSegment(fileNo);

			_mem.WriteMemory32(PARAM_2, fileNo);
			_mem.WriteMemory32(PARAM_3, LOG_SEGMENT + 1);
			_mem.WriteMemory32(PARAM_4, ACCESS_TYPE_HAS_DATA);

			RunCalls(AssembleCallg(MON_FSCNT, PARAM_2, PARAM_3, PARAM_4));

			Assert.That(_cpu.regs.ST.K, Is.True,
				"Connecting an already-connected file must set K");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_ILLEGAL_PARAMETER),
				"Must report 124 decimal (174B Illegal parameter) - it used to emit the invented 52, which the manual calls 'No such friend'");
		}
	}
}
