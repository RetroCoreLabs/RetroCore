//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.Machines.ND500.Shell;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Shell
{
	/// <summary>
	/// Phase 3 coverage: resolving a typed name to a domain.
	///
	/// The resolution rules are the interesting part and they are testable without executing
	/// anything - a real .DOM image is not needed to prove that the shell picks the right file,
	/// refuses to guess between two, and falls back to SYSTEM.
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Shell")]
	public class TestNd500MachineShell
	{
		private string _root;
		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;

		private sealed class ScriptedTerminal : INd500ShellTerminal
		{
			private readonly Queue<string> _input = new Queue<string>();
			private readonly StringBuilder _output = new StringBuilder();

			public ScriptedTerminal(params string[] lines)
			{
				for (int i = 0; i < lines.Length; i++) _input.Enqueue(lines[i]);
			}

			public string Output => _output.ToString();

			public void Write(string text) => _output.Append(text);

			public void WriteLine(string text) => _output.Append(text).Append('\n');

			public string ReadLine() => _input.Count > 0 ? _input.Dequeue() : null;
		}

		[SetUp]
		public void Setup()
		{
			_root = Path.Combine(Path.GetTempPath(), "nd500mshell-" + TestContext.CurrentContext.Test.ID);
			Directory.CreateDirectory(Path.Combine(_root, "SYSTEM"));
			Directory.CreateDirectory(Path.Combine(_root, "RONNY"));

			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);
			_mem.SetEndian(Endian.BigEndian);
			_cpu = new CpuND500(new Registers(), _systemBus);
		}

		[TearDown]
		public void TearDown()
		{
			_cpu = null;
			_systemBus = null;
			_mem = null;
			try
			{
				if (Directory.Exists(_root)) Directory.Delete(_root, true);
			}
			catch (IOException)
			{
				// A leftover temp directory must never fail a test.
			}
		}

		/// <summary>
		/// Write a PLACEHOLDER domain file.
		/// </summary>
		/// <remarks>
		/// Not a real DOM image, so loading it always fails - which is fine, because these tests
		/// are about RESOLUTION. A resolved-but-unloadable domain reports CANNOT LOAD DOMAIN, and
		/// that message is exactly what proves resolution got as far as picking this file.
		/// </remarks>
		private void MakeDomain(string user, string name)
		{
			File.WriteAllBytes(Path.Combine(_root, user, name + ".DOM"), new byte[] { 0 });
		}

		private string RunAsRonny(params string[] commands)
		{
			var lines = new List<string> { "LOGIN RONNY" };
			lines.AddRange(commands);
			lines.Add("EXIT");

			var term = new ScriptedTerminal(lines.ToArray());
			new Nd500MachineShell(term, _root, _cpu).Run();
			return term.Output;
		}

		/// <summary>A name that matches nothing reports NO SUCH COMMAND OR DOMAIN.</summary>
		[Test]
		public void UnknownDomain_ReportsNoSuchCommandOrDomain()
		{
			string output = RunAsRonny("NOSUCHDOMAIN");

			Assert.That(output, Does.Contain(Nd500Shell.MsgNoSuchCommandOrDomain));
		}

		/// <summary>
		/// An abbreviation matching two domains is AMBIGUOUS FILE NAME - the shell never guesses
		/// which program to run.
		/// </summary>
		[Test]
		public void AmbiguousDomainName_IsRefused()
		{
			MakeDomain("RONNY", "LEDGER");
			MakeDomain("RONNY", "LEDGES");

			string output = RunAsRonny("LEDGE");

			Assert.That(output, Does.Contain(Nd500MachineShell.MsgAmbiguousFileName));
		}

		/// <summary>
		/// An EXACT match wins outright even when longer names also match the abbreviation, which
		/// is what makes "LED" still run LED when LED-B03 exists alongside it.
		/// </summary>
		[Test]
		public void ExactMatch_WinsOverLongerCandidates()
		{
			MakeDomain("RONNY", "LED");
			MakeDomain("RONNY", "LED-B03");

			string output = RunAsRonny("LED");

			Assert.That(output, Does.Not.Contain(Nd500MachineShell.MsgAmbiguousFileName),
				"an exact hit must not be reported as ambiguous");
			Assert.That(output, Does.Contain(Nd500MachineShell.MsgCannotLoadDomain),
				"resolution reached a file and tried to load it");
			Assert.That(output, Does.Contain("LED.DOM"),
				"and it must be the EXACT match, not LED-B03");
		}

		/// <summary>
		/// RECOVER-DOMAIN with no name reports DOMAIN NAME MISSING rather than trying to run "".
		/// </summary>
		[Test]
		public void RecoverDomain_WithoutName_IsReported()
		{
			string output = RunAsRonny("RECOVER-DOMAIN");

			Assert.That(output, Does.Contain(Nd500MachineShell.MsgDomainNameMissing));
		}

		/// <summary>
		/// A domain in SYSTEM is reachable from another user's session - the own-user-then-SYSTEM
		/// fallback.
		/// </summary>
		[Test]
		public void DomainInSystem_IsReachableFromAnotherUser()
		{
			MakeDomain("SYSTEM", "SHAREDTOOL");

			string output = RunAsRonny("SHAREDTOOL");

			Assert.That(output, Does.Not.Contain(Nd500Shell.MsgNoSuchCommandOrDomain),
				"a SYSTEM domain must resolve for any user");
			Assert.That(output, Does.Contain("SHAREDTOOL.DOM"),
				"resolution must have reached the SYSTEM copy");
		}

		/// <summary>
		/// The user's OWN directory is searched first, so a local domain shadows a SYSTEM one of
		/// the same name.
		/// </summary>
		[Test]
		public void OwnDirectory_ShadowsSystem()
		{
			MakeDomain("RONNY", "TOOL");
			MakeDomain("SYSTEM", "TOOL");

			string output = RunAsRonny("TOOL");

			Assert.That(output, Does.Not.Contain(Nd500MachineShell.MsgAmbiguousFileName),
				"the same name in both directories is not ambiguous - own directory wins");
		}

		/// <summary>
		/// RECOVER-DOMAIN is abbreviable like every other command, and needs a session.
		/// </summary>
		[Test]
		public void RecoverDomain_IsAbbreviable_AndNeedsLogin()
		{
			var term = new ScriptedTerminal("REC", "EXIT");
			new Nd500MachineShell(term, _root, _cpu).Run();

			Assert.That(term.Output, Does.Contain(Nd500Shell.MsgNotLoggedIn),
				"REC resolves to RECOVER-DOMAIN, which requires a session");
		}

		/// <summary>
		/// Constructing the shell registers the MON 317B UECOM nested-command runner, so a program
		/// that invokes another program is no longer a no-op.
		/// </summary>
		[Test]
		public void Construction_RegistersTheNestedCommandRunner()
		{
			Assert.That(_cpu.SintranEmulation, Is.Not.Null, "precondition: SINTRAN emulation present");
			Assert.That(_cpu.SintranEmulation.ExecuteCommandHook, Is.Null, "not registered before construction");

			var term = new ScriptedTerminal("EXIT");
			var shell = new Nd500MachineShell(term, _root, _cpu);

			Assert.That(_cpu.SintranEmulation.ExecuteCommandHook, Is.Not.Null,
				"MON 317B must have a runner once the machine shell exists");
			Assert.That(shell, Is.Not.Null);
		}
	}
}
