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
	/// Regression coverage for the output calls that used to report SUCCESS while writing nothing:
	/// 22B M8OUT, 24B B8OUT and 504B DVOUTS.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is the defect class the whole audit was really about. A wrong error code is annoying; a
	/// call that says "wrote it" and did not is invisible until something much later reads the file
	/// back and finds it empty. Three ways it happened here:
	/// </para>
	/// <list type="bullet">
	/// <item><description>
	/// A device number in no known class fell through to a helper that quietly does nothing.
	/// </description></item>
	/// <item><description>
	/// A file opened READ-ONLY accepted output; the bytes went nowhere.
	/// </description></item>
	/// <item><description>
	/// No argument-count check, so the device number and buffer address were read from ADDRESS 0 and
	/// the write happened anyway.
	/// </description></item>
	/// </list>
	/// <para>
	/// Also locked in here: 504B must leave W1/I1 ALONE on success. It is output-only - all three
	/// parameters are inputs and there is no output register (ND-860228.2 EN p.383). Real NC keeps a
	/// live pointer in I1 across the call, and zeroing it shifted NC's whole downstream heap layout.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("MonitorCalls")]
	public class TestMON_DeviceOutputChecks
	{
		private CpuND500 _cpu;
		private RetroCore.SystemBus.SystemBus _systemBus;
		private RetroCore.SystemBus.SystemBus _mem;
		private QueuedConsoleIO _testConsole;
		private string _tempRoot;

		private const uint CODE_START = 0x1000;
		private const uint DATA_START = 0x2000;
		private const uint PARAM_0 = 0x2200;
		private const uint PARAM_1 = 0x2204;
		private const uint PARAM_2 = 0x2208;
		private const uint NAME_DESC = 0x2240;
		private const uint TYPE_DESC = 0x2248;
		private const uint NAME_TEXT = 0x2300;
		private const uint TYPE_TEXT = 0x2320;
		private const uint DATA_BUFFER = 0x2400;
		private const uint PST_BASE = 0x110000;
		private const uint DITBASE = 0x100000;

		private const uint SEGMENT_31_BASE = 0xF8000000;

		private const uint MON_M8OUT = SEGMENT_31_BASE + 18;    // 22B
		private const uint MON_B8OUT = SEGMENT_31_BASE + 20;    // 24B
		private const uint MON_OPEN = SEGMENT_31_BASE + 40;     // 50B
		private const uint MON_DVOUTS = SEGMENT_31_BASE + 324;  // 504B

		/// <summary>Decimal 111 = 157B "Missing parameter".</summary>
		private const uint ERR_MISSING_PARAMETER = 111;

		/// <summary>Decimal 124 = 174B "Illegal parameter".</summary>
		private const uint ERR_ILLEGAL_PARAMETER = 124;

		/// <summary>Decimal 24 = 030B "No such device name".</summary>
		private const uint ERR_NO_SUCH_DEVICE = 24;

		/// <summary>Access code 1 = sequential READ. The file must already exist.</summary>
		private const uint ACCESS_SEQUENTIAL_READ = 1;

		/// <summary>
		/// A device number in no class at all: characters are 0-63, files 64-127, terminals 1024+.
		/// </summary>
		private const uint DEVICE_IN_NO_CLASS = 200;

		/// <summary>Console device 1 - a real character device, used for the "this DOES work" cases.</summary>
		private const uint DEVICE_CONSOLE = 1;

		private MonUnimplBehavior _savedBehavior;

		[SetUp]
		public void Setup()
		{
			_mem = TestMemory.Create(16 * 1024 * 1024);
			_systemBus = _mem;
			_mem.SetEndian(Endian.BigEndian);

			_cpu = new CpuND500(new Registers(), _systemBus);

			_testConsole = new QueuedConsoleIO();

			_savedBehavior = SintranEmulation.UnimplBehavior;
			SintranEmulation.UnimplBehavior = MonUnimplBehavior.Continue;

			_tempRoot = Path.Combine(Path.GetTempPath(), "RetroCoreMonOutTest_" + TestContext.CurrentContext.Test.ID);

			// Put the file exactly where MON 50B will look for it, by asking the SAME translator the
			// handler uses. Do NOT hand-build <base>\GUEST\OUTTEST.DATA: SintranPath.CurrentUser is
			// STATIC and another fixture can leave it set to something else, and then this file sits
			// in a directory nobody opens - which is precisely what happened first time round.
			// (Since 29 December 2026 the user belongs to one processor and starts as GUEST.)
			//
			// The read-only tests need it to exist: access code 1 does not create anything (only the
			// writable modes retry with create).
			string hostPath = SintranPath.TranslateToHost("OUTTEST", "DATA", _tempRoot, SintranPath.DefaultUser);
			SintranPath.EnsureParentDirectory(hostPath);
			File.WriteAllBytes(hostPath, new byte[512]);

			if (_cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.ConsoleIO = _testConsole;
				_cpu.SintranEmulation.FileBaseDirectory = _tempRoot;
			}

			SetupMMUForSintran();
		}

		[TearDown]
		public void TearDown()
		{
			SintranEmulation.UnimplBehavior = _savedBehavior;

			_testConsole = null;
			_cpu = null;
			_systemBus = null;
			_mem = null;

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

		/// <summary>Open OUTTEST:DATA for SEQUENTIAL READ and return its file number.</summary>
		private uint OpenFileReadOnly()
		{
			WriteDescriptor(NAME_DESC, NAME_TEXT, "OUTTEST");
			WriteDescriptor(TYPE_DESC, TYPE_TEXT, "DATA");

			_mem.WriteMemory32(PARAM_0, 0);   // FileNo 0 = allocate one for me
			_mem.WriteMemory32(PARAM_1, ACCESS_SEQUENTIAL_READ);

			RunCalls(AssembleCallg(MON_OPEN, PARAM_0, PARAM_1, NAME_DESC, TYPE_DESC));

			Assert.That(_cpu.regs.ST.K, Is.False,
				$"Setup failed: could not open the file read-only (SINTRAN error {_cpu.regs.I1} decimal)");

			return _mem.ReadMemory32(PARAM_0);
		}

		// ─────────────────────────────────────────────────────────────
		// A 4-character file type must survive being read
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// Opening OUTTEST:DATA finds the file whose extension is DATA, not DAT.
		/// </summary>
		/// <remarks>
		/// <para>
		/// MON 50B passed 4 as the file-type buffer size, and ReadDescriptorString keeps
		/// maxLength-1 characters - so every 4-character SINTRAN type lost its last letter:
		/// DATA to DAT, SYMB to SYM, PROG to PRO. The open then looked for the wrong host file.
		/// Three of the four standard SINTRAN types are 4 characters long, so this hit almost
		/// everything.
		/// </para>
		/// <para>
		/// The temp directory contains OUTTEST.DATA and nothing else, so a truncated type finds
		/// nothing and the open fails with 46 "no such file name". The C has always sized this
		/// buffer 5 ("up to 4 chars", mon_50B_OpenFile.c:68-69).
		/// </para>
		/// </remarks>
		[Test]
		public void OPEN_WithAFourCharacterFileType_FindsTheRightFile()
		{
			uint fileNo = OpenFileReadOnly();

			Assert.That(fileNo, Is.GreaterThanOrEqualTo(64u),
				"A successful open must return a mass-storage file number (64-127)");
		}

		// ─────────────────────────────────────────────────────────────
		// A device in no class must be refused, not silently dropped
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// 22B M8OUT to a device number in no known class is refused.
		/// </summary>
		/// <remarks>
		/// Without the check the write fell through to a helper that quietly does nothing for an
		/// unknown device, so the call returned SUCCESS having written nothing at all - worse than
		/// any wrong error code, because nothing downstream can tell.
		/// </remarks>
		[Test]
		public void M8OUT_DeviceInNoClass_IsRefused()
		{
			_mem.WriteMemory32(PARAM_0, DEVICE_IN_NO_CLASS);
			_mem.WriteMemory32(PARAM_1, DATA_BUFFER);
			WriteBytes(DATA_BUFFER, new byte[] { (byte)'H', (byte)'I', 0, 0, 0, 0, 0, 0 });

			RunCalls(AssembleCallg(MON_M8OUT, PARAM_0, PARAM_1));

			Assert.That(_cpu.regs.ST.K, Is.True,
				"An unknown device must set K - returning success having written nothing is the bug this guards");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_NO_SUCH_DEVICE),
				"Must report 24 decimal (030B No such device name)");
		}

		/// <summary>
		/// 22B M8OUT is a DEVICE-only call: a mass-storage file number is an illegal parameter.
		/// </summary>
		/// <remarks>
		/// Note the code: 174B "illegal parameter", not a file-related error. The complaint is that
		/// this call does not take file numbers at all, not that the file is wrong.
		/// </remarks>
		[Test]
		public void M8OUT_FileNumber_IsRefusedAsIllegalParameter()
		{
			_mem.WriteMemory32(PARAM_0, 70);   // inside the mass-storage range 64-127
			_mem.WriteMemory32(PARAM_1, DATA_BUFFER);

			RunCalls(AssembleCallg(MON_M8OUT, PARAM_0, PARAM_1));

			Assert.That(_cpu.regs.ST.K, Is.True, "A file number given to a device-only call must set K");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_ILLEGAL_PARAMETER),
				"Must report 124 decimal (174B Illegal parameter) - the call does not take file numbers");
		}

		/// <summary>
		/// 504B DVOUTS to a device number in no known class is refused.
		/// </summary>
		[Test]
		public void DVOUTS_DeviceInNoClass_IsRefused()
		{
			_mem.WriteMemory32(PARAM_0, DEVICE_IN_NO_CLASS);
			_mem.WriteMemory32(PARAM_1, 2);
			_mem.WriteMemory32(PARAM_2, DATA_BUFFER);
			WriteBytes(DATA_BUFFER, new byte[] { (byte)'H', (byte)'I' });

			RunCalls(AssembleCallg(MON_DVOUTS, PARAM_0, PARAM_1, PARAM_2));

			Assert.That(_cpu.regs.ST.K, Is.True, "An unknown device must set K");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_NO_SUCH_DEVICE),
				"Must report 24 decimal (030B No such device name)");
		}

		// ─────────────────────────────────────────────────────────────
		// Missing argument counts
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// 22B and 24B called with no arguments must be refused.
		/// </summary>
		/// <remarks>
		/// Neither had a guard: both read the device number and the buffer address from ADDRESS 0
		/// and then wrote 8 bytes anyway.
		/// </remarks>
		[TestCase(MON_M8OUT, "22B M8OUT", TestName = "ArgCountGuard_22B_M8OUT")]
		[TestCase(MON_B8OUT, "24B B8OUT", TestName = "ArgCountGuard_24B_B8OUT")]
		public void OutputCallWithNoArguments_ReportsMissingParameter(uint monAddress, string name)
		{
			RunCalls(AssembleCallg(monAddress));

			Assert.That(_cpu.regs.ST.K, Is.True,
				$"MON {name} with no arguments must set K, not write 8 bytes from address 0");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_MISSING_PARAMETER),
				$"MON {name} must report 111 decimal (157B Missing parameter)");
		}

		// ─────────────────────────────────────────────────────────────
		// Writing to a file opened READ-ONLY
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// 504B DVOUTS to a file opened read-only is refused.
		/// </summary>
		/// <remarks>
		/// Without this the call accepted the output and reported success, and the bytes went
		/// nowhere.
		/// </remarks>
		[Test]
		public void DVOUTS_ToAReadOnlyFile_IsRefused()
		{
			uint fileNo = OpenFileReadOnly();

			_mem.WriteMemory32(PARAM_0, fileNo);
			_mem.WriteMemory32(PARAM_1, 2);
			_mem.WriteMemory32(PARAM_2, DATA_BUFFER);
			WriteBytes(DATA_BUFFER, new byte[] { (byte)'H', (byte)'I' });

			RunCalls(AssembleCallg(MON_DVOUTS, PARAM_0, PARAM_1, PARAM_2));

			Assert.That(_cpu.regs.ST.K, Is.True,
				"Output to a read-only file must set K - accepting it and dropping the bytes is silent data loss");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_ILLEGAL_PARAMETER),
				"Must report 124 decimal (174B Illegal parameter)");
		}

		/// <summary>
		/// 24B B8OUT to a file opened read-only is refused.
		/// </summary>
		[Test]
		public void B8OUT_ToAReadOnlyFile_IsRefused()
		{
			uint fileNo = OpenFileReadOnly();

			_mem.WriteMemory32(PARAM_0, fileNo);
			_mem.WriteMemory32(PARAM_1, DATA_BUFFER);
			WriteBytes(DATA_BUFFER, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });

			RunCalls(AssembleCallg(MON_B8OUT, PARAM_0, PARAM_1));

			Assert.That(_cpu.regs.ST.K, Is.True, "8-byte output to a read-only file must set K");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_ILLEGAL_PARAMETER),
				"Must report 124 decimal (174B Illegal parameter)");
		}

		// ─────────────────────────────────────────────────────────────
		// 504B must not touch W1 on the success path
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// DVOUTS leaves W1/I1 exactly as the caller had it when the write succeeds.
		/// </summary>
		/// <remarks>
		/// DVOUTS is output-only: DeviceNo, NoOfBytes and Buffer are all inputs and there is no
		/// output parameter or output register (ND-860228.2 EN p.383), unlike its sibling 503B
		/// DVINST which has an explicit NoOfBytesRet. Real NC keeps a live pointer in I1 across this
		/// call and goes on using it, so zeroing I1 - the old behaviour - clobbered that pointer and
		/// shifted NC's downstream heap layout. This was a confirmed cross-emulator divergence.
		/// </remarks>
		[Test]
		public void DVOUTS_OnSuccess_LeavesW1Untouched()
		{
			const uint callerPointer = 0x0801CA58;   // the shape of value NC actually keeps in I1

			_mem.WriteMemory32(PARAM_0, DEVICE_CONSOLE);
			_mem.WriteMemory32(PARAM_1, 2);
			_mem.WriteMemory32(PARAM_2, DATA_BUFFER);
			WriteBytes(DATA_BUFFER, new byte[] { (byte)'H', (byte)'I' });

			byte[] call = AssembleCallg(MON_DVOUTS, PARAM_0, PARAM_1, PARAM_2);

			// Set I1 AFTER the program is laid out but immediately before execution, so nothing
			// between here and the MON call can disturb it.
			WriteBytes(CODE_START, call);
			_cpu.regs.PC = CODE_START;
			_cpu.regs.P = CODE_START;
			_cpu.regs.I1 = callerPointer;

			uint endAddress = CODE_START + (uint)call.Length;
			int cycles = 0;
			while (_cpu.regs.PC < endAddress
				&& (_cpu.StopMode & (StopMode.CRASHED | StopMode.HALT)) == 0
				&& cycles < 2000)
			{
				_cpu.ExecuteOne();
				cycles++;
			}

			Assert.That(_cpu.regs.ST.K, Is.False, "Output to the console must succeed");
			Assert.That(_cpu.regs.I1, Is.EqualTo(callerPointer),
				"DVOUTS must leave W1 alone on success - NC keeps a live pointer there across the call");
		}
	}
}
