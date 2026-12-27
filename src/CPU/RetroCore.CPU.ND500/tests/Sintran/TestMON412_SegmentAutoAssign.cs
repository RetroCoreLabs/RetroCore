//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// MON 412B FSCNT with LogSegmentNo = 0 must pick a free segment and say which.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is the fix for the ND-500 C compile. Diffing the C emulator's instruction trace
	/// against ours over the HELLO compile, the two agree for 34,155 stack frames and then part
	/// company inside NC-A06:
	/// </para>
	/// <code>
	/// 0x0801F08B  call MON 412B,$4,b.20,b.24,b.28,IND(b.32)   C: -&gt; I1=00000005
	/// 0x0800DD19  by1 := 0x080158FF                           C: -&gt; I1=5   C#: 0
	/// 0x0800DD1F  w1 putbf b.24,$27,$5                        C: 5&lt;&lt;27 = 0x28000000
	/// 0x0800DE0C  by1 =: IND(b.24)(r2)                        C#: stores via NULL -&gt; trap
	/// </code>
	/// <para>
	/// NC asks 412B for "first free segment" (LogSegmentNo = 0) and builds a segment BASE
	/// ADDRESS out of the answer. Our 412B wrote the INPUT back instead of the segment it
	/// actually used, so NC got 0, built a null base, and its next store trapped. The trap put
	/// NC in its error handler at 0x0801E9xx - the loop that was tripping the step ceiling.
	/// So the runaway was the symptom and this is the cause.
	/// </para>
	/// <para>
	/// Segment 2 is the expected answer: the DOM loader takes 0 and 1, so the C's allocator
	/// scans upward from 2 (nd500x alloc_backed_segment), and so does
	/// <c>FindFreeSegmentInDomain</c>.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	public class TestMON412_SegmentAutoAssign
	{
		/// <summary>SINTRAN's "give me the first free segment" request.</summary>
		private const uint FirstFreeSegment = 0;

		/// <summary>Lowest segment the allocator may hand out - 0 and 1 belong to the loader.</summary>
		private const uint LowestAssignableSegment = 2;

		/// <summary>AccessType 0 = "file contains initial data" (a content hint, not a permission).</summary>
		private const uint AccessTypeHasData = 0;

		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;
		private string _scratchFile;

		[SetUp]
		public void Setup()
		{
			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);
			_mem.SetEndian(Endian.BigEndian);
			_cpu = new CpuND500(new Registers(), _systemBus);

			// A real file with real bytes: the connect path loads the file's contents, and a
			// missing or empty file would exercise the "leave the pages zeroed" shortcut instead.
			_scratchFile = Path.Combine(Path.GetTempPath(), "RetroCoreFscnt_" + Guid.NewGuid().ToString("N") + ".DATA");
			File.WriteAllBytes(_scratchFile, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
		}

		[TearDown]
		public void TearDown()
		{
			try
			{
				if (_scratchFile != null && File.Exists(_scratchFile)) File.Delete(_scratchFile);
			}
			catch (IOException)
			{
				// A locked temp file must never fail a test that already made its point.
			}

			_cpu = null;
			_systemBus = null;
			_mem = null;
		}

		/// <summary>
		/// Asking for segment 0 must return a real segment number, not the 0 that was asked for.
		/// </summary>
		[Test]
		public void ConnectFileAsSegment_WithSegmentZero_AssignsTheFirstFreeSegment()
		{
			_cpu.EnableMMU();

			bool connected = _cpu.ConnectFileAsSegment(
				domain: 0,
				segment: FirstFreeSegment,
				accessType: AccessTypeHasData,
				writable: true,
				hostPath: _scratchFile,
				out uint assignedSegment);

			TestContext.WriteLine($"requested segment 0 -> assigned {assignedSegment}");

			Assert.That(connected, Is.True,
				"Connecting a file with 'first free segment' must succeed - there are 30 free segments here");

			Assert.That(assignedSegment, Is.Not.EqualTo(FirstFreeSegment),
				"Segment 0 is the REQUEST for a free segment, never a valid answer. Handing the " +
				"request back is what made NC-A06 build a null segment base and trap.");

			Assert.That(assignedSegment, Is.EqualTo(LowestAssignableSegment),
				"The first free segment is 2: the DOM loader owns 0 and 1, so the scan starts at 2");
		}

		/// <summary>
		/// The assigned segment must be the one that actually carries the mapping.
		/// </summary>
		/// <remarks>
		/// Reporting a number the mapping does not live on would be worse than reporting 0: the
		/// caller would address a segment that is not there and read zeros without any error.
		/// </remarks>
		[Test]
		public void ConnectFileAsSegment_AssignedSegment_IsTheOneThatCarriesTheCapability()
		{
			_cpu.EnableMMU();

			bool connected = _cpu.ConnectFileAsSegment(
				domain: 0,
				segment: FirstFreeSegment,
				accessType: AccessTypeHasData,
				writable: true,
				hostPath: _scratchFile,
				out uint assignedSegment);

			Assert.That(connected, Is.True, "the connect must succeed before its result means anything");

			uint mappedByte = _cpu.ReadVirtualMemory(assignedSegment << 27);
			TestContext.WriteLine($"first byte of segment {assignedSegment} = 0x{mappedByte:X2}");

			Assert.That(mappedByte, Is.EqualTo(1u),
				$"Segment {assignedSegment} must hold the file's first byte, or the number reported " +
				"back does not name the segment the file was actually mapped onto");
		}
	}
}
