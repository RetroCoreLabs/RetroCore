//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
	/// <summary>
	/// Demand-grown segments behind MON 412B FSCNT: connecting a file, growing it as the program
	/// writes, and writing the pages back.
	///
	/// Before this existed, 412B only recorded "MappedAsSegment = true" and a program that built
	/// its output by writing through a connected segment lost everything - the ND linker writing a
	/// :DOM is exactly that pattern.
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Segments")]
	public class TestND500_GrowableSegments
	{
		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;
		private string _dir;

		/// <summary>Page size on the ND-500: 2 KB.</summary>
		private const int PageSize = 2048;

		[SetUp]
		public void Setup()
		{
			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);
			_mem.SetEndian(Endian.BigEndian);
			_cpu = new CpuND500(new Registers(), _systemBus);

			_dir = Path.Combine(Path.GetTempPath(), "nd500seg-" + TestContext.CurrentContext.Test.ID);
			Directory.CreateDirectory(_dir);
		}

		[TearDown]
		public void TearDown()
		{
			_cpu = null;
			_systemBus = null;
			_mem = null;
			try
			{
				if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
			}
			catch (IOException)
			{
				// A leftover temp directory must never fail a test.
			}
		}

		private string FilePath(string name) => Path.Combine(_dir, name);

		/// <summary>
		/// Connecting an EXISTING file loads its bytes into the segment, so the program reads what
		/// the file holds.
		/// </summary>
		[Test]
		public void Connect_LoadsExistingFileContents()
		{
			string path = FilePath("DATA.DAT");
			var contents = new byte[] { 0x11, 0x22, 0x33, 0x44 };
			File.WriteAllBytes(path, contents);

			bool ok = _cpu.ConnectFileAsSegment(domain: 0, segment: 5, accessType: 2, writable: true, hostPath: path);

			Assert.That(ok, Is.True, "connecting an existing file must succeed");

			// Write it straight back out - what came in must go out unchanged.
			string outPath = FilePath("OUT.DAT");
			int rc = _cpu.WriteBackFileSegment(0, 5, outPath);

			Assert.That(rc, Is.EqualTo(1), "write-back must report that it wrote");

			byte[] written = File.ReadAllBytes(outPath);
			Assert.That(written.Length, Is.EqualTo(PageSize), "one mapped page is written whole");
			Assert.That(written[0], Is.EqualTo(0x11));
			Assert.That(written[1], Is.EqualTo(0x22));
			Assert.That(written[2], Is.EqualTo(0x33));
			Assert.That(written[3], Is.EqualTo(0x44));
		}

		/// <summary>
		/// AccessType 1 is "uninitialized empty file": the segment's pages stay zeroed and the
		/// file's own length says nothing about how much the program may address.
		/// </summary>
		[Test]
		public void Connect_AccessType1_LeavesPagesZeroed()
		{
			string path = FilePath("EMPTY.DAT");
			File.WriteAllBytes(path, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });

			bool ok = _cpu.ConnectFileAsSegment(domain: 0, segment: 6, accessType: 1, writable: true, hostPath: path);
			Assert.That(ok, Is.True);

			string outPath = FilePath("OUT1.DAT");
			_cpu.WriteBackFileSegment(0, 6, outPath);

			// Nothing was mapped, so nothing is written back - the file stays as it was.
			Assert.That(File.Exists(outPath), Is.True);
			byte[] written = File.ReadAllBytes(outPath);
			Assert.That(written.Length, Is.EqualTo(0),
				"an untouched uninitialized segment maps no pages, so write-back emits nothing");
		}

		/// <summary>
		/// A read-only connection is not written back, even if the pages exist.
		/// </summary>
		[Test]
		public void WriteBack_ReadOnlySegment_WritesNothing()
		{
			string path = FilePath("RO.DAT");
			File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });

			_cpu.ConnectFileAsSegment(domain: 0, segment: 7, accessType: 0, writable: false, hostPath: path);

			int rc = _cpu.WriteBackFileSegment(0, 7, FilePath("RO-OUT.DAT"));

			Assert.That(rc, Is.EqualTo(0), "a read-only segment has nothing to flush");
			Assert.That(File.Exists(FilePath("RO-OUT.DAT")), Is.False);
		}

		/// <summary>
		/// Writing back a segment that was never connected is a no-op rather than an error.
		/// </summary>
		[Test]
		public void WriteBack_UnknownSegment_IsANoOp()
		{
			int rc = _cpu.WriteBackFileSegment(0, 31, FilePath("NOPE.DAT"));

			Assert.That(rc, Is.EqualTo(0));
		}

		/// <summary>
		/// Releasing a segment clears the domain's data capability, so the logical segment number
		/// can be connected again.
		/// </summary>
		/// <remarks>
		/// Load-bearing rather than tidiness: CONVERT-DOM-A03 closes and re-opens a file
		/// mid-conversion and re-connects it to the SAME logical segment, which is refused while
		/// the capability is still set.
		/// </remarks>
		[Test]
		public void Release_ClearsCapability_SoTheSegmentCanBeReused()
		{
			string path = FilePath("REUSE.DAT");
			File.WriteAllBytes(path, new byte[] { 9 });

			_cpu.ConnectFileAsSegment(domain: 0, segment: 8, accessType: 2, writable: true, hostPath: path);
			Assert.That(_cpu.GetDataCapability(0, 8), Is.Not.EqualTo(0), "connecting sets the capability");

			_cpu.ReleaseFileSegment(0, 8);
			Assert.That(_cpu.GetDataCapability(0, 8), Is.EqualTo(0), "releasing must clear it");

			bool again = _cpu.ConnectFileAsSegment(domain: 0, segment: 8, accessType: 2, writable: true, hostPath: path);
			Assert.That(again, Is.True, "the same logical segment must be connectable again");
		}

		/// <summary>
		/// Two different domains may each connect their own segment 5 without colliding.
		/// </summary>
		[Test]
		public void Connect_IsPerDomain()
		{
			string a = FilePath("A.DAT");
			string b = FilePath("B.DAT");
			File.WriteAllBytes(a, new byte[] { 0xAA });
			File.WriteAllBytes(b, new byte[] { 0xBB });

			Assert.That(_cpu.ConnectFileAsSegment(1, 5, 2, true, a), Is.True);
			Assert.That(_cpu.ConnectFileAsSegment(2, 5, 2, true, b), Is.True);

			_cpu.WriteBackFileSegment(1, 5, FilePath("A-OUT.DAT"));
			_cpu.WriteBackFileSegment(2, 5, FilePath("B-OUT.DAT"));

			Assert.That(File.ReadAllBytes(FilePath("A-OUT.DAT"))[0], Is.EqualTo(0xAA));
			Assert.That(File.ReadAllBytes(FilePath("B-OUT.DAT"))[0], Is.EqualTo(0xBB));
		}

		/// <summary>
		/// A file larger than one page spans several pages and every one of them is written back at
		/// its correct offset.
		/// </summary>
		[Test]
		public void Connect_MultiPageFile_RoundTripsEveryPage()
		{
			string path = FilePath("BIG.DAT");
			var contents = new byte[PageSize * 3];
			for (int i = 0; i < contents.Length; i++) contents[i] = (byte)(i & 0xFF);
			// Distinct markers at the start of each page so a mis-ordered page is obvious.
			contents[0] = 0xE0;
			contents[PageSize] = 0xE1;
			contents[PageSize * 2] = 0xE2;
			File.WriteAllBytes(path, contents);

			Assert.That(_cpu.ConnectFileAsSegment(0, 9, 2, true, path), Is.True);

			string outPath = FilePath("BIG-OUT.DAT");
			Assert.That(_cpu.WriteBackFileSegment(0, 9, outPath), Is.EqualTo(1));

			byte[] written = File.ReadAllBytes(outPath);
			Assert.That(written.Length, Is.EqualTo(PageSize * 3), "all three pages are written");
			Assert.That(written[0], Is.EqualTo(0xE0), "page 0 at offset 0");
			Assert.That(written[PageSize], Is.EqualTo(0xE1), "page 1 at offset 2048");
			Assert.That(written[PageSize * 2], Is.EqualTo(0xE2), "page 2 at offset 4096");
			Assert.That(written[100], Is.EqualTo(contents[100]), "page contents survive intact");
		}
	}
}
