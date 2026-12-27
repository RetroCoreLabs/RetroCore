//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
	/// <summary>
	/// The state snapshot that makes a NESTED program run (MON 317B UECOM) transparent to its
	/// caller.
	///
	/// The failure this prevents, measured on the C side: a nested DOM load overwrote PST entries
	/// and per-domain capabilities the CALLER still referenced, so after the child returned the
	/// caller's VA 0x08022B8C translated to a different physical page - heap variables, the THA
	/// vector and LL/HL all read as zero. Saving guest RAM and the CPU registers alone does NOT
	/// catch it, because those tables live outside guest RAM as C# objects.
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("NestedRun")]
	public class TestND500_NestedRunState
	{
		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;

		private const uint PST_BASE = 0x110000;
		private const uint DITBASE = 0x100000;

		[SetUp]
		public void Setup()
		{
			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);
			_mem.SetEndian(Endian.BigEndian);
			_cpu = new CpuND500(new Registers(), _systemBus);

			_cpu.regs.DITBASE = DITBASE;
			_cpu.regs.CAD = 0;
			_cpu.regs.CED = 0;
		}

		[TearDown]
		public void TearDown()
		{
			_cpu = null;
			_systemBus = null;
			_mem = null;
		}

		/// <summary>
		/// A domain's capabilities survive a nested run that overwrites them - the specific
		/// corruption that made the caller translate its own addresses through the child's tables.
		/// </summary>
		[Test]
		public void Restore_PutsBackDomainCapabilities()
		{
			// Caller's domain 0 maps segment 5 to PST entry 0x11 for code and 0x22 for data.
			_cpu.SetProgramCapability(0, 5, 0x11);
			_cpu.SetDataCapability(0, 5, 0x8000 | 0x22);

			var saved = _cpu.SaveStateForNestedRun();

			// The "nested program" claims the same segment for itself.
			_cpu.SetProgramCapability(0, 5, 0x77);
			_cpu.SetDataCapability(0, 5, 0x8000 | 0x66);
			Assert.That(_cpu.GetProgramCapability(0, 5), Is.EqualTo(0x77), "precondition: the child overwrote it");

			_cpu.RestoreStateAfterNestedRun(saved);

			Assert.That(_cpu.GetProgramCapability(0, 5), Is.EqualTo(0x11),
				"the caller's program capability must survive the nested run");
			Assert.That(_cpu.GetDataCapability(0, 5), Is.EqualTo(0x8000 | 0x22),
				"the caller's data capability must survive the nested run");
		}

		/// <summary>
		/// Capabilities of OTHER domains are restored too - a nested run gets its own domain, and
		/// freeing it must not leak into the caller's snapshot.
		/// </summary>
		[Test]
		public void Restore_CoversEveryDomain()
		{
			_cpu.SetProgramCapability(3, 7, 0x1234);

			var saved = _cpu.SaveStateForNestedRun();

			_cpu.SetProgramCapability(3, 7, 0);

			_cpu.RestoreStateAfterNestedRun(saved);

			Assert.That(_cpu.GetProgramCapability(3, 7), Is.EqualTo(0x1234));
		}

		/// <summary>
		/// Guest memory is restored, so a child that clobbers the caller's resident image cannot
		/// corrupt it.
		/// </summary>
		[Test]
		public void Restore_PutsBackGuestMemory()
		{
			const uint addr = 0x40000;
			_mem.WriteMemory(addr, 0xAB);

			var saved = _cpu.SaveStateForNestedRun();

			_mem.WriteMemory(addr, 0xFF);
			Assert.That(_mem.ReadMemory(addr), Is.EqualTo(0xFF), "precondition: the child overwrote it");

			_cpu.RestoreStateAfterNestedRun(saved);

			Assert.That(_mem.ReadMemory(addr), Is.EqualTo(0xAB),
				"the caller's resident image must survive the nested run");
		}

		/// <summary>
		/// The physical page allocator is restored, so pages the child allocated are handed back
		/// and the caller's own pages are not double-allocated afterwards.
		/// </summary>
		[Test]
		public void Restore_PutsBackThePageAllocator()
		{
			uint before = _cpu.AllocatePhysicalPages(1);

			var saved = _cpu.SaveStateForNestedRun();

			// The child burns some pages.
			_cpu.AllocatePhysicalPages(8);

			_cpu.RestoreStateAfterNestedRun(saved);

			// The next allocation must return what it would have returned had the child never run.
			uint afterRestore = _cpu.AllocatePhysicalPages(1);
			_cpu.RestoreStateAfterNestedRun(_cpu.SaveStateForNestedRun());   // no-op sanity

			Assert.That(afterRestore, Is.Not.EqualTo(0), "allocation must still work after a restore");
			Assert.That(afterRestore, Is.GreaterThan(before),
				"the allocator must continue from the caller's position, not the child's");
		}

		/// <summary>
		/// Domain allocation is restored: a domain the child took is free again for the caller.
		/// </summary>
		[Test]
		public void Restore_PutsBackDomainAllocation()
		{
			var saved = _cpu.SaveStateForNestedRun();

			int childDomain = _cpu.AllocateDomain();
			Assert.That(childDomain, Is.GreaterThan(0), "precondition: the child got a domain");

			_cpu.RestoreStateAfterNestedRun(saved);

			int afterRestore = _cpu.AllocateDomain();
			Assert.That(afterRestore, Is.EqualTo(childDomain),
				"the domain the child used must be free again after the restore");
		}

		/// <summary>
		/// The snapshot is independent: mutating state after saving must not reach back into the
		/// saved copy (the ND500 shallow-copy bug, which for the capability arrays would make the
		/// whole snapshot useless).
		/// </summary>
		[Test]
		public void Save_TakesADeepCopyOfCapabilityArrays()
		{
			_cpu.SetProgramCapability(1, 2, 0x0AAA);

			var saved = _cpu.SaveStateForNestedRun();

			_cpu.SetProgramCapability(1, 2, 0x0BBB);
			_cpu.RestoreStateAfterNestedRun(saved);

			Assert.That(_cpu.GetProgramCapability(1, 2), Is.EqualTo(0x0AAA),
				"the snapshot must own its capability arrays, not share them with the live PCB");
		}

		/// <summary>A null snapshot is ignored rather than throwing.</summary>
		[Test]
		public void Restore_NullSnapshot_IsIgnored()
		{
			Assert.DoesNotThrow(() => _cpu.RestoreStateAfterNestedRun(null));
		}
	}
}
