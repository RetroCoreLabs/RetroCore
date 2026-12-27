//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Test mode (ND-11.021.1 chapter 7) of the 3112 floppy DMA controller, as the Z80 firmware
// ROM 34300G does it (test dispatcher 1CDCH, handlers 1D15H-1E0CH), plus the firmware
// behaviours around it that the TPE FLOPPY-STREA-C03 program depends on: RFT dropping at
// command start, status word 1 in the data-out register after a command, the device clear
// reset values, command 036 READ EXTENDED STATUS, errors 025/026/030/043 and the diskette
// damage marks of tests 16-18 seen by READ DATA, CHECK FLOPPY and FORMAT TRACK.
//
// The device runs through its real IOX handlers with a dictionary as ND-100 memory (the
// DMA events) and an in-memory 1261568-byte diskette (ND 1024-byte double-sided format:
// 8 sectors x 77 tracks x 2 sides) behind the block callbacks. Byte k of the diskette is
// (k * 7 + 3) & 0xFF so that any block can be recognised.
//
// One assertion per check of the nd100x unit test tests/test_floppy_dma_testmode.c, same
// messages, grouped into one [Test] per section so that sequences (mark, read, write, read)
// keep their order.

using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerFloppyDMA
{
	[TestFixture]
	public class TestNDBusFloppyDMATestMode
	{
		// Register offsets (matching internal enum Register)
		const int ReadData = 0;
		const int ReadStatusRegister1 = 2;
		const int LoadControlWord = 3;
		const int LoadPointerHigh = 5;
		const int LoadPointerLow = 7;

		// Control word bits
		const ushort CW_INTERRUPT = 0x0002; // bit 1: interrupt on RFT
		const ushort CW_TEST_MODE = 0x0008; // bit 3
		const ushort CW_CLEAR = 0x0010;     // bit 4
		const ushort CW_EXECUTE = 0x0100;   // bit 8

		// Hardware status bits
		const ushort ST_ACTIVE = 0x0004; // bit 2: device active
		const ushort ST_RFT = 0x0008;    // bit 3: ready for transfer
		const ushort ST_OR = 0x0010;     // bit 4: OR of errors

		// Function codes (command word bits 0-5)
		const ushort FuncReadData = 0x00;
		const ushort FuncWriteData = 0x01;
		const ushort FuncReadExtendedStatus = 0x1E;
		const ushort FuncReadFormat = 0x22;
		const ushort FuncFormatTrack = 0x2D;
		const ushort FuncCheckFloppy = 0x2E;

		// Error codes (status word 1 bits 9-14)
		const int ErrCrc = 5;
		const int ErrSectorNotFound = 6;
		const int ErrTrackNotFound = 7;
		const int ErrMicroprogramOutOfRange = 0x15; // oct 25
		const int ErrTimeout = 0x16;                // oct 26
		const int ErrTrackOutOfRange = 0x18;        // oct 30
		const int ErrIllegalCommand = 0x23;         // oct 43

		const int IdentCode = 17; // octal 21
		const int Level = 11;

		const int ImageBytes = 1261568;
		const int Z80RamBase = NDBusFloppyDMA.Z80RamBase;

		NDBusFloppyDMA _floppy = null!;
		Dictionary<uint, ushort> _mem = null!;
		byte[] _image = null!;

		[SetUp]
		public void Setup()
		{
			Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
			Logger.SetLogLevel(Logger.LogLevel.Error);
			Logger.SetDestination(Logger.LogDestination.Console);

			_floppy = new NDBusFloppyDMA(thumbwheel: 0);

			// ND-100 memory for the DMA (no DMABus in the unit test, so the events are used).
			_mem = new Dictionary<uint, ushort>();
			_floppy.OnReadWordByVirtualAddress += (uint addr, out int data) =>
			{ data = _mem.TryGetValue(addr, out var v) ? v : 0; };
			_floppy.OnWriteWordByVirtualAddress += (addr, d) => _mem[addr] = d;

			// A recognisable diskette in unit 0: byte k of the image = (k * 7 + 3) & 0xFF.
			_image = new byte[ImageBytes];
			for (int k = 0; k < ImageBytes; k++)
				_image[k] = (byte)(k * 7 + 3);

			_floppy.ControllerId = "floppy0";
			_floppy.IsMountedCallback = (id, u) => u == 0;
			_floppy.DeviceInfoCallback = (id, u) =>
				new DeviceInfo { Size = u == 0 ? ImageBytes : 0, IsReadOnly = false };
			_floppy.BlockReadCallback = (id, u, pos, count) =>
			{
				if (u != 0 || pos + count > ImageBytes)
					throw new ArgumentOutOfRangeException(nameof(pos));
				byte[] b = new byte[count];
				Array.Copy(_image, pos, b, 0, count);
				return b;
			};
			_floppy.BlockWriteCallback = (id, u, pos, data) =>
			{
				if (u != 0 || pos + data.Length > ImageBytes)
					throw new ArgumentOutOfRangeException(nameof(pos));
				Array.Copy(data, 0, _image, pos, data.Length);
			};

			// Master clear, as the machine does it.
			_floppy.Reset();
		}

		// ---- IOX helpers ----

		ushort Status() => _floppy.Read(ReadStatusRegister1);
		ushort DataOut() => _floppy.Read(ReadData);
		ushort Mem(uint addr) => _mem.TryGetValue(addr, out var v) ? v : (ushort)0;
		bool Irq() => (_floppy.InterruptBits & (1 << Level)) != 0;

		/// <summary>Control word for a test: ND-11.021.1 Table 2 gives e.g. 016410 octal for test 14.</summary>
		static ushort TestCw(int test, bool irq)
		{
			return (ushort)((test << 9) | CW_EXECUTE | CW_TEST_MODE | (irq ? CW_INTERRUPT : 0));
		}

		/// <summary>IODELAY_FLOPPY = 300 ticks; flush a bit past that so the queued completion fires.</summary>
		void Flush()
		{
			for (int i = 0; i < 305; i++)
				_floppy.Clock();
		}

		/// <summary>Load POH (IOX +5), POM:POL (IOX +7) and start the test (IOX +3).</summary>
		void StartTest(int test, byte poh, ushort pomPol, bool irq)
		{
			_floppy.Write(LoadPointerHigh, poh);
			_floppy.Write(LoadPointerLow, pomPol);
			_floppy.Write(LoadControlWord, TestCw(test, irq));
		}

		/// <summary>Start a test and let it finish (the floppy delay callback).</summary>
		void RunTest(int test, byte poh, ushort pomPol)
		{
			StartTest(test, poh, pomPol, false);
			Flush();
		}

		/// <summary>Build a command block at cbAddr and run a normal floppy command (bit 8 only).
		/// Format 3 = 1024 bytes/sector, bit 2 = double sided (format field 7).</summary>
		void RunCommand(uint cb, ushort command, ushort diskAddress, ushort memAddress, ushort sectorCount)
		{
			_mem[cb + 0] = (ushort)(command | (0x7 << 8)); // format 7: 1024 B/s, DS
			_mem[cb + 1] = diskAddress;
			_mem[cb + 2] = 0;
			_mem[cb + 3] = memAddress;
			_mem[cb + 4] = 0; // bit 15 clear: sector count
			_mem[cb + 5] = sectorCount;
			_mem[cb + 6] = 0;
			_mem[cb + 7] = 0;
			_floppy.Write(LoadPointerHigh, 0);
			_floppy.Write(LoadPointerLow, (ushort)cb);
			_floppy.Write(LoadControlWord, CW_EXECUTE);
			Flush();
		}

		/// <summary>Error code from status word 1 (command block +6), bits 9-14.</summary>
		int ErrorCodeOf(uint cb) => (Mem(cb + 6) >> 9) & 0x3F;

		static ushort ImageWord(byte[] image, int byteOffset) =>
			(ushort)((image[byteOffset] << 8) | image[byteOffset + 1]);

		// ===== 0. Reset =====

		[Test]
		public void Reset_DataOut_ReadsFirmwareResetValue()
		{
			Assert.That(_floppy.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("01560")), "thumbwheel 0 is IOX 1560");
			Assert.That(DataOut(), Is.EqualTo(0x0008), "after reset IOX +0 reads DLO=8, DHI=0 (ROM 003FH-0045H)");
		}

		// ===== 1. Test number = control word bits 9-15 =====

		[Test]
		public void TestNumber_IsControlWordBits9To15()
		{
			RunTest(2, 0x11, 0x2233);
			Assert.That(DataOut(), Is.EqualTo(0x2233), "T2 via (CW >> 9) & 0x7F: DLO = POL, DHI = POM");
			// Test 66 = 64 + 2: bit 15 set. Only bits 9-13 would make this test 2 again.
			RunTest(66, 0x11, 0x2233);
			Assert.That(DataOut(), Is.EqualTo(0), "test 66 is not test 2: bits 9-15 are the test number");
			Assert.That(Status() & ST_RFT, Is.Not.Zero, "an out-of-table test number still finishes");
		}

		// ===== 2. Busy / finish / interrupt behaviour (T0, T1) =====

		[Test]
		public void T0_BusyThenFinish_InterruptOnlyWithBit1()
		{
			StartTest(0, 0, 0, false);
			Assert.That((Status() & ST_ACTIVE) != 0 && (Status() & ST_RFT) == 0, Is.True, "T0 started: device active, RFT clear");
			Assert.That(_floppy.InterruptBits, Is.Zero, "no interrupt while a test runs");
			Flush();
			Assert.That((Status() & ST_ACTIVE) == 0 && (Status() & ST_RFT) != 0, Is.True, "T0 finished: device idle, RFT set");
			Assert.That(_floppy.InterruptBits, Is.Zero, "T0 without control word bit 1: no interrupt");
			StartTest(0, 0, 0, true);
			Flush();
			Assert.That(Irq(), Is.True, "T0 with bit 1: interrupt on level 11");
			Assert.That(_floppy.DbgIdent(Level), Is.EqualTo(IdentCode), "ident code 021 answers the interrupt");
		}

		[Test]
		public void T1_StopController_EndedByTheWatchdogWithError026()
		{
			StartTest(1, 0, 0, true);
			Assert.That((Status() & ST_ACTIVE) != 0 && (Status() & ST_RFT) == 0, Is.True, "T1: busy");
			Flush();
			Assert.That((Status() & ST_ACTIVE) != 0 && (Status() & ST_RFT) == 0, Is.True,
				"T1 does not finish by itself (JR 1D15H): still busy after the floppy delay");
			Assert.That(_floppy.InterruptBits, Is.Zero, "T1: no interrupt even with bit 1");

			// The watchdog: 80 chained chunks of 65535 ticks; it must end exactly when the last
			// chunk expires, with error 026, RFT and the interrupt.
			long total = (long)NDBusFloppyDMA.WatchdogChunks * NDBusFloppyDMA.WatchdogChunkTicks;
			for (long t = 305; t < total - 1; t++)
				_floppy.Clock();
			Assert.That(Status() & ST_RFT, Is.Zero, "T1 still busy one tick before the watchdog chunks are used up");
			_floppy.Clock();
			Assert.That(Status() & ST_RFT, Is.Not.Zero, "T1 ends after the watchdog chunks (ROM 0066H NMI counter -> 1EB0H)");
			Assert.That(((DataOut() >> 9) & 0x3F) == ErrTimeout && (DataOut() & ST_RFT) != 0, Is.True,
				"T1 watchdog: IOX +0 reads status word 1 with error 026 and RFT");
			Assert.That((Status() & ST_OR) != 0 && Irq(), Is.True, "T1 watchdog: OR-of-errors set and the interrupt raised");
			_floppy.DbgIdent(Level);
		}

		[Test]
		public void T1_EndedByDeviceClear_AndByTheNextControlWord()
		{
			StartTest(1, 0, 0, true);
			Flush();
			Assert.That(Status() & ST_RFT, Is.Zero, "T1 again: busy");
			_floppy.Write(LoadControlWord, CW_CLEAR);
			Assert.That((Status() & ST_ACTIVE) == 0 && (Status() & ST_RFT) != 0, Is.True, "device clear ends the T1 loop");
			StartTest(1, 0, 0, false);
			RunTest(2, 0x00, 0x1234);
			Assert.That(DataOut() == 0x1234 && (Status() & ST_RFT) != 0, Is.True,
				"the next control word after T1 runs its test normally");
		}

		// ===== 3. Register tests T2, T3, T6, T22/T23 =====

		[Test]
		public void RegisterTests_T2_T3_T6_T22_T23()
		{
			RunTest(2, 0xAB, 0xBEEF);
			Assert.That(DataOut(), Is.EqualTo(0xBEEF), "T2: DHI:DLO = POM:POL");
			RunTest(3, 0xAB, 0xBEEF);
			Assert.That(DataOut(), Is.EqualTo(0x00AB), "T3: DLO = POH, DHI = 0");
			RunTest(6, 0xAB, 0xBEEF);
			Assert.That(DataOut(), Is.EqualTo(0x6000),
				"T6: first address above the RAM in DHI:DLO (ROM 1D38H, probe 02DCH), not in POL/POM");
			RunTest(22, 0x00, 0x27F0);
			Assert.That(DataOut(), Is.EqualTo(0), "T22 writes nothing to the data-out register");
			RunTest(23, 0x00, 0x0000);
			Assert.That(DataOut(), Is.EqualTo(0x27F0), "T23: DHI:DLO = SP loaded by T22");
		}

		// ===== 4. Z80 byte access T4 / T5 =====

		[Test]
		public void Z80ByteAccess_T4_T5_RamStagingBufferAndRomHead()
		{
			RunTest(4, 0x5A, 0x3000);
			RunTest(4, 0xA5, 0x3001);
			RunTest(5, 0x00, 0x3000);
			Assert.That(DataOut(), Is.EqualTo(0x005A), "T5 reads back the byte T4 wrote at 3000H");
			RunTest(5, 0x00, 0x3001);
			Assert.That(DataOut(), Is.EqualTo(0x00A5), "T5 reads back the byte T4 wrote at 3001H");
			RunTest(5, 0x00, 0x2200);
			Assert.That(DataOut(), Is.EqualTo(_image[0]), "T5 at 2200H: the staging buffer holds diskette byte 0");
			RunTest(5, 0x00, 0x2200 + 0x140);
			Assert.That(DataOut(), Is.EqualTo(_image[0x140]), "T5 at 2340H: diskette byte 140H");
			RunTest(5, 0x00, 0x1000);
			Assert.That(DataOut(), Is.EqualTo(0), "T5 outside the modelled window reads 0");
			RunTest(5, 0x00, 0x0060);
			Assert.That(DataOut(), Is.EqualTo(0xED), "T5 at ROM 0060H reads the 34300G byte EDH");
			RunTest(5, 0x00, 0x0061);
			Assert.That(DataOut(), Is.EqualTo(0x59), "T5 at ROM 0061H reads the 34300G byte 59H");
			RunTest(5, 0x00, 0x0000);
			Assert.That(DataOut(), Is.EqualTo(0xDB), "T5 at ROM 0000H reads IN A,(61H) = DBH");
		}

		// ===== 5. T9 / T10 128-byte block DMA with the ROM address formula =====

		[Test]
		public void BlockDma_T9_T10_RomAddressFormula()
		{
			// POH = 2 -> Z80 2180H (ROM 1E78H), not the manual's 2080H.
			for (int w = 0; w < 64; w++)
				_mem[(uint)(0x1000 + w)] = (ushort)(0xC000 + w * 0x0101);
			RunTest(10, 2, 0x1000); // ND-100 1000H -> Z80 block 2
			RunTest(5, 0, 0x2180);
			Assert.That(DataOut(), Is.EqualTo(0xC0), "T10 POH=2 landed at Z80 2180H (high byte of word 0)");
			RunTest(5, 0, 0x2181);
			Assert.That(DataOut(), Is.EqualTo(0x00), "T10: low byte of word 0 at 2181H");
			RunTest(5, 0, 0x2180 + 127);
			Assert.That(DataOut(), Is.EqualTo(0x3F), "T10: last byte of the block (word 63 low byte)");
			RunTest(5, 0, 0x2080);
			Assert.That(DataOut(), Is.EqualTo(0), "T10 POH=2 did not use the manual's 2080H (still empty)");
			for (int w = 0; w < 64; w++)
				_mem[(uint)(0x2000 + w)] = 0;
			RunTest(9, 2, 0x2000); // Z80 block 2 -> ND-100 2000H
			bool same = true;
			for (int w = 0; w < 64; w++)
				if (Mem((uint)(0x2000 + w)) != Mem((uint)(0x1000 + w))) same = false;
			Assert.That(same, Is.True, "T9 POH=2 copied the block back word for word");
			// POH = 1 -> 2000H, POH = 3 -> 2100H, POH = 0 -> 2080H, POH = 5 -> 2200H (staging).
			RunTest(10, 1, 0x1000);
			Assert.That(_floppy.DbgZ80Ram(0x2000), Is.EqualTo(0xC0), "T10 POH=1 -> 2000H");
			RunTest(10, 3, 0x1000);
			Assert.That(_floppy.DbgZ80Ram(0x2100), Is.EqualTo(0xC0), "T10 POH=3 -> 2100H");
			RunTest(10, 0, 0x1000);
			Assert.That(_floppy.DbgZ80Ram(0x2080), Is.EqualTo(0xC0), "T10 POH=0 -> 2080H");
			for (int w = 0; w < 64; w++)
				_mem[(uint)(0x2000 + w)] = 0;
			RunTest(9, 5, 0x2000);
			Assert.That(Mem(0x2000), Is.EqualTo(ImageWord(_image, 0)),
				"T9 POH=5 reads the staging buffer at 2200H as big-endian words");
			Assert.That(DataOut(), Is.EqualTo(0), "T9/T10 leave the data-out register at 0");
		}

		// ===== 6. T11 compare =====

		[Test]
		public void Compare_T11_LdirCountLeft()
		{
			for (int i = 0; i < 128; i++)
			{
				_floppy.DbgSetZ80Ram(0x3100 + i, (byte)(i * 3));
				_floppy.DbgSetZ80Ram(0x3180 + i, (byte)(i * 3));
			}
			RunTest(11, 0, 0x3100);
			Assert.That(DataOut(), Is.EqualTo(0), "T11: equal blocks -> 0");
			_floppy.DbgSetZ80Ram(0x3180 + 5, (byte)(_floppy.DbgZ80Ram(0x3180 + 5) ^ 0xFF)); // first mismatch at index 5
			_floppy.DbgSetZ80Ram(0x3180 + 9, (byte)(_floppy.DbgZ80Ram(0x3180 + 9) ^ 0xFF));
			RunTest(11, 0, 0x3100);
			Assert.That(DataOut(), Is.EqualTo(127 - 5), "T11: mismatch at byte 5 -> LDIR count left = 122");
			_floppy.DbgSetZ80Ram(0x3180 + 5, (byte)(_floppy.DbgZ80Ram(0x3180 + 5) ^ 0xFF));
			_floppy.DbgSetZ80Ram(0x3180 + 9, (byte)(_floppy.DbgZ80Ram(0x3180 + 9) ^ 0xFF));
			_floppy.DbgSetZ80Ram(0x3100, (byte)(_floppy.DbgZ80Ram(0x3100) ^ 0x01)); // mismatch at byte 0
			RunTest(11, 0, 0x3100);
			Assert.That(DataOut(), Is.EqualTo(127), "T11: mismatch at byte 0 -> 127");
		}

		// ===== 7. T13 / T14 with the parameter field, both directions, odd count =====

		[Test]
		public void ParameterFieldDma_T13_T14()
		{
			// Field at ND-100 word 0x0700 (via POH:POM:POL = 000700H): +0 ND-100 address 0x0800,
			// +1 Z80 address 0x3400, +2 byte count 7 -> 3 words moved, 7th byte not moved.
			_mem[0x0700] = 0x0800;
			_mem[0x0701] = 0x3400;
			_mem[0x0702] = 7;
			_mem[0x0800] = 0x1122;
			_mem[0x0801] = 0x3344;
			_mem[0x0802] = 0x5566;
			_mem[0x0803] = 0x7788;
			for (int i = 0; i < 8; i++)
				_floppy.DbgSetZ80Ram(0x3400 + i, 0xEE);
			RunTest(13, 0x00, 0x0700);
			Assert.That(_floppy.DbgZ80Ram(0x3400) == 0x11 && _floppy.DbgZ80Ram(0x3401) == 0x22, Is.True,
				"T13: word +0 high byte first at the even Z80 address");
			Assert.That(_floppy.DbgZ80Ram(0x3402) == 0x33 && _floppy.DbgZ80Ram(0x3403) == 0x44 &&
				_floppy.DbgZ80Ram(0x3404) == 0x55 && _floppy.DbgZ80Ram(0x3405) == 0x66, Is.True,
				"T13: words 1 and 2 big-endian");
			Assert.That(_floppy.DbgZ80Ram(0x3406) == 0xEE && _floppy.DbgZ80Ram(0x3407) == 0xEE, Is.True,
				"T13: odd count 7 -> floor(7/2) = 3 words, byte 6 untouched");
			Assert.That(DataOut(), Is.EqualTo(0), "T13: IOX +0 reads 0 afterwards (no status word 1)");

			// Z80 -> ND-100: change the Z80 bytes, read them back into another ND-100 area.
			byte[] z = { 0xA1, 0xB2, 0xC3, 0xD4, 0xE5, 0xF6, 0x07 };
			for (int i = 0; i < z.Length; i++)
				_floppy.DbgSetZ80Ram(0x3400 + i, z[i]);
			_mem[0x0700] = 0x0900;
			_mem[0x0702] = 7;
			_mem[0x0900] = _mem[0x0901] = _mem[0x0902] = _mem[0x0903] = 0xFFFF;
			RunTest(14, 0x00, 0x0700);
			Assert.That(Mem(0x0900) == 0xA1B2 && Mem(0x0901) == 0xC3D4 && Mem(0x0902) == 0xE5F6, Is.True,
				"T14: 3 words, even Z80 byte = ND-100 high byte");
			Assert.That(Mem(0x0903), Is.EqualTo(0xFFFF), "T14: odd count -> the 4th word is not written");
			Assert.That(DataOut(), Is.EqualTo(0), "IOX +0 reads 0 after T14 (ROM: no status word 1 write)");
			Assert.That((Status() & ST_RFT) != 0 && (Status() & ST_OR) == 0, Is.True,
				"T14 ends with RFT set and no error bits");

			// 24-bit pointer: the field at ND-100 word 0x1_0400 is unset memory, so it reads as
			// zeros -> count 0 = 65536 bytes, rejected by the window check, nothing moved.
			_mem[0x0A00] = 0x55AA;
			RunTest(14, 0x01, 0x0400);
			Assert.That(Mem(0x0A00), Is.EqualTo(0x55AA), "T14 with POH=1 fetches the field from word 10400H, not 0400H");

			// The SINTRAN floppy monitor's real use: ND-100 words 0120 octal, Z80 2340H, 06C0H bytes.
			const uint target = 80; // 0120 octal
			_mem[0x0700] = (ushort)target;
			_mem[0x0701] = 0x2340;
			_mem[0x0702] = 0x06C0;
			RunTest(14, 0x00, 0x0700);
			Assert.That(Mem(target), Is.EqualTo(ImageWord(_image, 0x140)),
				"T14 from 2340H: first word = diskette bytes 140H,141H");
			Assert.That(Mem(target + 863), Is.EqualTo(ImageWord(_image, 0x140 + 1726)),
				"T14 from 2340H: word 863 = diskette bytes 7FEH,7FFH (end of the staging buffer)");
		}

		// ===== 8. T24 FD1797 command: restore / seek / step =====

		[Test]
		public void FdcCommand_T24_RestoreSeekStep()
		{
			RunTest(24, 0x00, 0x0008); // restore
			Assert.That(DataOut(), Is.EqualTo(0x0004), "T24 restore: track 0, status bit 2 (track 0)");
			RunTest(24, 0x2A, 0x0018); // seek to track 42
			Assert.That(DataOut(), Is.EqualTo(0x2A00), "T24 seek: DHI = track register 42, status 0");
			RunTest(24, 0x00, 0x0058); // step in with update
			Assert.That(DataOut(), Is.EqualTo(0x2B00), "T24 step in (update): track 43");
			RunTest(24, 0x00, 0x0078); // step out with update
			Assert.That(DataOut(), Is.EqualTo(0x2A00), "T24 step out (update): track 42");
			RunTest(24, 0x00, 0x0088); // type II read sector: no drive model, status 0
			Assert.That(DataOut(), Is.EqualTo(0x2A00), "T24 type II command: track unchanged, status 0");
		}

		// ===== 9. T16 / T17 / T18 damage marks and the read command =====

		[Test]
		public void DamageMarks_T16_T17_T18_SeenByReadData()
		{
			// Unit 0 (FDVSEL bit 0), track 1, sector 3: logical (1*2+0)*8 + 2 = 18.
			const uint cb = 0x0600;
			RunCommand(cb, FuncReadData, 18, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(0), "read of logical sector 18 is clean before T16");
			Assert.That(Mem(0x4000), Is.EqualTo(ImageWord(_image, 18 * 1024)),
				"read of logical sector 18 delivers the image data");
			RunTest(16, 0x01, (1 << 8) | 3);
			Assert.That(DataOut(), Is.EqualTo(0), "T16: IOX +0 reads 0 (ROM: no status word 1)");
			RunCommand(cb, FuncReadData, 18, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(ErrCrc), "read of the T16 sector: error 05 CRC error");
			Assert.That(Status() & ST_OR, Is.Not.Zero, "CRC error sets OR-of-errors in the hardware status");
			Assert.That(DataOut() == Mem(cb + 6) && ((DataOut() >> 9) & 0x3F) == ErrCrc, Is.True,
				"after a command IOX +0 reads status word 1 (ROM 06B3H: 071CH/0721H)");
			RunCommand(cb, FuncReadData, 17, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(0), "the sector before it is still clean");
			RunCommand(cb, FuncReadData, 16, 0x4000, 4);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(ErrCrc), "a multi-sector read crossing the damaged sector fails");
			_mem[0x4000] = 0x1234;
			for (uint w = 1; w < 512; w++)
				_mem[0x4000 + w] = 0;
			RunCommand(cb, FuncWriteData, 18, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(0), "writing the damaged sector succeeds");
			RunCommand(cb, FuncReadData, 18, 0x5000, 1);
			Assert.That(ErrorCodeOf(cb) == 0 && Mem(0x5000) == 0x1234, Is.True,
				"after the write the sector reads clean with the new data");
			// T18: sector 1 of track 5 = logical 80. T17: whole track 6 = logical 96..103.
			RunTest(18, 0x01, 5 << 8);
			RunCommand(cb, FuncReadData, 80, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(ErrSectorNotFound),
				"T18 track 5: sector 1 (logical 80) reads as 06 sector not found");
			RunCommand(cb, FuncReadData, 81, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(0), "T18 track 5: sector 2 (logical 81) is clean");
			RunTest(17, 0x01, 6 << 8);
			RunCommand(cb, FuncReadData, 103, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(ErrTrackNotFound),
				"T17 track 6: its last sector on side 0 (logical 103) reads as 07 track not found");
			RunCommand(cb, FuncReadData, 104, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(0), "T17 track 6: side 1 (logical 104) is not marked");
			// Unit 1 (FDVSEL bit 1) marks do not touch unit 0.
			RunTest(16, 0x02, (1 << 8) | 3);
			RunCommand(cb, FuncReadData, 18, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(0), "a T16 on unit 1 leaves unit 0's sector clean");
			Assert.That(_image[80 * 1024] == unchecked((byte)(80 * 1024 * 7 + 3)) &&
				_image[96 * 1024] == unchecked((byte)(96 * 1024 * 7 + 3)), Is.True,
				"T16/T17/T18 did not write the image");
		}

		// ===== 10. A command with control word bit 1: no interrupt on the old RFT at the IOX,
		//           the interrupt comes with the completion =====

		[Test]
		public void Command_WithInterruptBit_NoEarlyInterrupt_InterruptAtCompletion()
		{
			const uint cb = 0x0600;
			_floppy.Write(LoadControlWord, CW_CLEAR); // idle with RFT set
			_mem[cb + 0] = (ushort)(FuncReadFormat | (0x7 << 8));
			_mem[cb + 1] = 0;
			_mem[cb + 5] = 0;
			_floppy.Write(LoadPointerHigh, 0);
			_floppy.Write(LoadPointerLow, (ushort)cb);
			Assert.That(Status() & ST_RFT, Is.Not.Zero, "idle before the command: RFT set");
			_floppy.Write(LoadControlWord, (ushort)(CW_EXECUTE | CW_INTERRUPT | 0x2000));
			Assert.That((Status() & ST_RFT) == 0 && (Status() & ST_ACTIVE) != 0, Is.True,
				"the control word drops RFT and raises device active at once");
			Assert.That(_floppy.InterruptBits, Is.Zero, "no interrupt on the old RFT when the command starts");
			Flush();
			Assert.That((Status() & ST_RFT) != 0 && Irq(), Is.True, "completion: RFT set and the interrupt raised");
			Assert.That(_floppy.DbgIdent(Level), Is.EqualTo(IdentCode), "IDENT answers it");
		}

		// ===== 11. Read extended status (036 octal) =====

		[Test]
		public void ReadExtendedStatus_036_BoardNumberAndVersion()
		{
			// What the TPE FLOPPY-STREA program uses to name the card: word count 1 -> the board
			// number only; count 0 -> all 23 words.
			const uint cb = 0x0600;
			_mem[cb + 0] = FuncReadExtendedStatus;
			_mem[cb + 1] = 0;
			_mem[cb + 2] = 0;
			_mem[cb + 3] = 0x4800;
			_mem[cb + 4] = 0x8000; // word count
			_mem[cb + 5] = 1;
			_mem[0x4800] = 0xFFFF;
			_mem[0x4801] = 0xFFFF;
			_floppy.Write(LoadPointerHigh, 0);
			_floppy.Write(LoadPointerLow, (ushort)cb);
			_floppy.Write(LoadControlWord, CW_EXECUTE);
			Flush();
			Assert.That(Mem(0x4800) == 0x0C28 && Mem(0x4801) == 0xFFFF, Is.True,
				"036 with word count 1: board number 3112 only");
			Assert.That(ErrorCodeOf(cb) == 0 && (Status() & ST_RFT) != 0, Is.True, "036 completes with RFT, no error");
			_mem[cb + 5] = 0;
			for (uint w = 0; w < 24; w++)
				_mem[0x4800 + w] = 0xFFFF;
			_floppy.Write(LoadControlWord, CW_EXECUTE);
			Flush();
			Assert.That(Mem(0x4801), Is.EqualTo(0x0006), "036 word 1: sub version 0, micro program version 6 (G)");
			Assert.That(Mem(0x4802) == 0x2200 && Mem(0x4803) == 0x4000, Is.True,
				"036 words 2-3: buffer start 2200H, RAM size 4000H");
			Assert.That(((Mem(0x480C) >> 9) & 0x3F) == 0 && (Mem(0x480C) & 0x8000) == 0, Is.True,
				"036 word 12: status word 1 with no error code and bit 15 clear");
			Assert.That(Mem(0x4816) == 0 && Mem(0x4817) == 0xFFFF, Is.True,
				"036 with count 0: 23 words written, the 24th untouched");
			Assert.That(Mem(cb + 11), Is.EqualTo(23), "036 status block: 23 words transferred");
		}

		// ===== 12. Device clear (control word bit 4) restarts the Z80 =====

		[Test]
		public void DeviceClear_FirmwareResetValues_MarksStay()
		{
			// The firmware reset leaves DLO = 8, DHI = 0 (what TPE ACTIVATE-SELFTEST reads as
			// "self-test error 0").
			const uint cb = 0x0600;
			RunTest(6, 0, 0);
			Assert.That(DataOut(), Is.EqualTo(0x6000), "T6 left 6000H in the data-out register");
			RunTest(16, 0x01, (2 << 8) | 1);
			RunCommand(cb, FuncReadData, 32, 0x4000, 1);
			Assert.That(Status() & ST_OR, Is.Not.Zero, "a CRC error is pending before the clear");
			_floppy.Write(LoadControlWord, CW_CLEAR);
			Assert.That(DataOut(), Is.EqualTo(0x0008), "after device clear IOX +0 reads 0008H (ROM 003FH-0045H)");
			Assert.That((Status() & ST_OR) == 0 && (Status() & ST_RFT) != 0, Is.True,
				"after device clear: no error bits, RFT set");
			RunCommand(cb, FuncReadData, 32, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(ErrCrc), "the clear does not repair the diskette (T16 mark stays)");
			RunCommand(cb, FuncWriteData, 32, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(0), "the write of the marked sector repairs it");
		}

		// ===== 13. CHECK FLOPPY and FORMAT TRACK, the way TPE PROVOKE-ERRORS code 5 uses them =====

		[Test]
		public void CheckFloppy_FormatTrack_HonourTheMarks()
		{
			// Format the test track, T16 on it, CHECK FLOPPY must give error 05 with the failing
			// sector in LAST MEMADDR, FORMAT TRACK repairs it. Track 38 = logical 608.
			const uint cb = 0x0600;
			RunCommand(cb, FuncFormatTrack, 608, 0, 1);
			RunCommand(cb, FuncCheckFloppy, 608, 0, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(0), "CHECK FLOPPY on a clean sector: no error");
			RunTest(16, 0x01, (38 << 8) | 1);
			RunCommand(cb, FuncCheckFloppy, 608, 0, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(ErrCrc), "CHECK FLOPPY on the T16 sector: error 05");
			Assert.That(Mem(cb + 9) == ((38 << 8) | 1) && Mem(cb + 8) == 0, Is.True,
				"CHECK FLOPPY: LAST MEMADDR = side 0, track 38, sector 1");
			RunCommand(cb, FuncCheckFloppy, 600, 0, 16);
			Assert.That(ErrorCodeOf(cb) == ErrCrc && Mem(cb + 9) == ((38 << 8) | 1), Is.True,
				"CHECK FLOPPY over 16 sectors stops at the first damaged one");
			RunCommand(cb, FuncFormatTrack, 608, 0, 1);
			RunCommand(cb, FuncCheckFloppy, 608, 0, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(0), "FORMAT TRACK repaired the T16 sector");
			RunTest(18, 0x01, (38 << 8) | 1);
			RunCommand(cb, FuncCheckFloppy, 608, 0, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(ErrSectorNotFound), "CHECK FLOPPY after T18: error 06");
			RunCommand(cb, FuncFormatTrack, 608, 0, 1);
			RunTest(17, 0x01, (38 << 8) | 1);
			RunCommand(cb, FuncCheckFloppy, 608, 0, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(ErrTrackNotFound), "CHECK FLOPPY after T17: error 07");
			RunCommand(cb, FuncFormatTrack, 608, 0, 1);
			RunCommand(cb, FuncCheckFloppy, 608, 0, 1);
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(0), "FORMAT TRACK repaired the T17 track");
		}

		// ===== 14. TPE PROVOKE-ERRORS codes 25, 30 and 43 =====

		[Test]
		public void ProvokeErrors_025_030_043()
		{
			const uint cb = 0x0600;
			RunTest(4, 0xFF, 0x2A00); // FFH = RST 38H at 2A00H
			StartTest(15, 0xFF, 0x2A00, false);
			Assert.That(Status() & ST_RFT, Is.Zero, "T15 into FFH: busy until the error completion");
			Flush();
			Assert.That(((DataOut() >> 9) & 0x3F) == ErrMicroprogramOutOfRange &&
				(Status() & ST_RFT) != 0 && (Status() & ST_OR) != 0, Is.True,
				"T15 into FFH: error 025 microprogram out of range in IOX +0, RFT and OR set");
			RunTest(4, 0x00, 0x2A00); // 00H = NOP: not runnable here, finishes clean
			RunTest(15, 0x00, 0x2A00);
			Assert.That((Status() & ST_OR) == 0 && DataOut() == 0, Is.True, "T15 into a NOP: finishes without error");
			RunCommand(cb, FuncCheckFloppy, 1232, 0, 1); // track 77
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(ErrTrackOutOfRange), "CHECK FLOPPY at track 77: error 030");
			RunCommand(cb, FuncReadData, 1216, 0x4000, 1); // track 76, last good
			Assert.That(ErrorCodeOf(cb), Is.EqualTo(0), "read at track 76: in range");
			RunCommand(cb, 0x3A, 608, 0x4000, 1);
			Assert.That(ErrorCodeOf(cb) == ErrIllegalCommand && (Status() & ST_RFT) != 0, Is.True,
				"function code 072: error 043 illegal command, RFT set");
		}

		// ===== 15. Tests with no observable effect still finish =====

		[Test]
		public void QuietTests_FinishWithRftAndDataOutZero()
		{
			int[] quiet = { 7, 12, 15, 19, 20, 21, 25 };
			bool allFinished = true;
			for (int i = 0; i < quiet.Length; i++)
			{
				RunTest(quiet[i], 0x01, 0x0000);
				if ((Status() & ST_RFT) == 0 || DataOut() != 0)
					allFinished = false;
			}
			Assert.That(allFinished, Is.True, "T7/T12/T15/T19/T20/T21/T25 finish with RFT set and data-out 0");
			RunTest(8, 0x00, 0x0071);
			Assert.That(DataOut() == 0 && (Status() & ST_RFT) != 0, Is.True, "T8: no Z80 ports -> DLO 0");
		}
	}
}
