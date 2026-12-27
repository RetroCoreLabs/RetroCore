//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Machines.ND500.Shell;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Shell
{
	/// <summary>
	/// Phase 2 coverage for the ND-500 shell: the SINTRAN file-maintenance commands and the COMPS
	/// name matcher they filter with.
	///
	/// Each test gets its own temporary SINTRAN root, so nothing touches a real image.
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Shell")]
	public class TestNd500ShellFileCommands
	{
		private string _root;

		/// <summary>A terminal that replays scripted input and records everything written.</summary>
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
			_root = Path.Combine(Path.GetTempPath(), "nd500shell-" + TestContext.CurrentContext.Test.ID);
			Directory.CreateDirectory(Path.Combine(_root, "SYSTEM"));
			Directory.CreateDirectory(Path.Combine(_root, "RONNY"));
		}

		[TearDown]
		public void TearDown()
		{
			try
			{
				if (Directory.Exists(_root)) Directory.Delete(_root, true);
			}
			catch (IOException)
			{
				// A leftover temp directory must never fail a test.
			}
		}

		/// <summary>Run a session as user RONNY and return everything the shell wrote.</summary>
		private string RunAsRonny(params string[] commands)
		{
			var lines = new List<string> { "LOGIN RONNY" };
			lines.AddRange(commands);
			lines.Add("EXIT");

			var term = new ScriptedTerminal(lines.ToArray());
			new Nd500Shell(term, _root).Run();
			return term.Output;
		}

		private string UserFile(string user, string name) => Path.Combine(_root, user, name);

		// ─────────────────────────────────────────────────────────────
		// The COMPS matcher
		// ─────────────────────────────────────────────────────────────

		/// <summary>An empty pattern part matches anything, which is how ":DOM" filters by type.</summary>
		[TestCase(":DOM", "LINKER.DOM", ExpectedResult = true, TestName = "Comps_TypeOnly_Matches")]
		[TestCase(":DOM", "LINKER.NRF", ExpectedResult = false, TestName = "Comps_TypeOnly_RejectsOtherType")]
		[TestCase("LI:DOM", "LINKER.DOM", ExpectedResult = true, TestName = "Comps_AbbreviatedName")]
		[TestCase("LINKER", "LINKER.DOM", ExpectedResult = true, TestName = "Comps_NameOnlyMatchesAnyType")]
		[TestCase("LINK*", "LINKER.DOM", ExpectedResult = true, TestName = "Comps_StarMatchesOneChar")]
		[TestCase("XYZ", "LINKER.DOM", ExpectedResult = false, TestName = "Comps_DifferentName")]
		[TestCase(":dom", "LINKER.DOM", ExpectedResult = true, TestName = "Comps_PatternIsUpshifted")]
		[TestCase("", "LINKER.DOM", ExpectedResult = true, TestName = "Comps_EmptyPatternMatchesAll")]
		public bool SintranNameMatch_FollowsCompsRules(string pattern, string hostName)
		{
			return SintranNameMatch.Matches(pattern, hostName);
		}

		/// <summary>
		/// Running out of supplied name is a PREFIX match - this is what makes SINTRAN names
		/// abbreviatable - while ending together is EXACT, which the scanner prefers outright.
		/// </summary>
		[Test]
		public void SintranNameMatch_DistinguishesExactFromPrefix()
		{
			Assert.That(SintranNameMatch.Compare("LINKER", "LINKER"), Is.EqualTo(SintranNameCompare.ExactMatch));
			Assert.That(SintranNameMatch.Compare("LI", "LINKER"), Is.EqualTo(SintranNameCompare.PrefixMatch));
			Assert.That(SintranNameMatch.Compare("LX", "LINKER"), Is.EqualTo(SintranNameCompare.NoMatch));
		}

		// ─────────────────────────────────────────────────────────────
		// CREATE-FILE / DELETE-FILE
		// ─────────────────────────────────────────────────────────────

		/// <summary>CREATE-FILE applies SINTRAN's default type :DATA when none is given.</summary>
		[Test]
		public void CreateFile_DefaultsToTypeDATA()
		{
			RunAsRonny("CREATE-FILE HELLO");

			Assert.That(File.Exists(UserFile("RONNY", "HELLO.DATA")), Is.True,
				"CREATE-FILE with no type must create NAME.DATA in the user's directory");
		}

		/// <summary>An explicit NAME:TYPE becomes the host NAME.TYPE.</summary>
		[Test]
		public void CreateFile_ExplicitTypeIsUsed()
		{
			RunAsRonny("CREATE-FILE HELLO:SYMB");

			Assert.That(File.Exists(UserFile("RONNY", "HELLO.SYMB")), Is.True);
			Assert.That(File.Exists(UserFile("RONNY", "HELLO.DATA")), Is.False);
		}

		/// <summary>Names are upper-cased, as SINTRAN does.</summary>
		[Test]
		public void CreateFile_UpperCasesTheName()
		{
			RunAsRonny("CREATE-FILE hello:symb");

			Assert.That(File.Exists(UserFile("RONNY", "HELLO.SYMB")), Is.True);
		}

		/// <summary>Creating over an existing file is refused, not silently overwritten.</summary>
		[Test]
		public void CreateFile_ExistingFile_IsRefused()
		{
			File.WriteAllText(UserFile("RONNY", "HELLO.DATA"), "keep me");

			string output = RunAsRonny("CREATE-FILE HELLO");

			Assert.That(output, Does.Contain(Nd500Shell.MsgFileAlreadyExists));
			Assert.That(File.ReadAllText(UserFile("RONNY", "HELLO.DATA")), Is.EqualTo("keep me"),
				"a refused CREATE-FILE must not truncate the existing file");
		}

		/// <summary>DELETE-FILE removes the file; a missing one reports NO SUCH FILE NAME.</summary>
		[Test]
		public void DeleteFile_RemovesFile_AndReportsMissingOne()
		{
			File.WriteAllText(UserFile("RONNY", "GONE.DATA"), "x");

			string output = RunAsRonny("DELETE-FILE GONE:DATA", "DELETE-FILE NOSUCH:DATA");

			Assert.That(File.Exists(UserFile("RONNY", "GONE.DATA")), Is.False);
			Assert.That(output, Does.Contain(Nd500Shell.MsgNoSuchFileName));
		}

		/// <summary>
		/// DELETE-FILE applies NO default type, so a bare name does not silently delete NAME.DATA.
		/// </summary>
		[Test]
		public void DeleteFile_HasNoDefaultType()
		{
			File.WriteAllText(UserFile("RONNY", "KEEP.DATA"), "x");

			string output = RunAsRonny("DELETE-FILE KEEP");

			Assert.That(File.Exists(UserFile("RONNY", "KEEP.DATA")), Is.True,
				"a bare name must not resolve to NAME.DATA for DELETE-FILE");
			Assert.That(output, Does.Contain(Nd500Shell.MsgNoSuchFileName));
		}

		// ─────────────────────────────────────────────────────────────
		// TYPE
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// TYPE translates SINTRAN's CR line terminator to LF, collapses CRLF, and drops NUL
		/// padding, so the host terminal renders the text correctly.
		/// </summary>
		[Test]
		public void Type_TranslatesCrToLf_CollapsesCrLf_AndDropsNuls()
		{
			var bytes = new byte[] { (byte)'A', 0x0D, (byte)'B', 0x0D, 0x0A, (byte)'C', 0x00, 0x00 };
			File.WriteAllBytes(UserFile("RONNY", "TEXT.SYMB"), bytes);

			string output = RunAsRonny("TYPE TEXT:SYMB");

			Assert.That(output, Does.Contain("A\nB\nC"), "CR -> LF, CRLF collapsed, NULs dropped");
		}

		/// <summary>TYPE falls back to the SYSTEM directory, so shared files are reachable.</summary>
		[Test]
		public void Type_FallsBackToSystemDirectory()
		{
			File.WriteAllBytes(UserFile("SYSTEM", "SHARED.SYMB"), Encoding.ASCII.GetBytes("shared"));

			string output = RunAsRonny("TYPE SHARED:SYMB");

			Assert.That(output, Does.Contain("shared"));
			Assert.That(output, Does.Not.Contain(Nd500Shell.MsgNoSuchFileName));
		}

		/// <summary>A file that is nowhere reports NO SUCH FILE NAME.</summary>
		[Test]
		public void Type_MissingFile_ReportsNoSuchFileName()
		{
			string output = RunAsRonny("TYPE NOSUCH:SYMB");

			Assert.That(output, Does.Contain(Nd500Shell.MsgNoSuchFileName));
		}

		// ─────────────────────────────────────────────────────────────
		// RENAME-FILE / COPY-FILE
		// ─────────────────────────────────────────────────────────────

		/// <summary>RENAME-FILE moves the file to the new name.</summary>
		[Test]
		public void RenameFile_MovesTheFile()
		{
			File.WriteAllText(UserFile("RONNY", "OLD.DATA"), "body");

			RunAsRonny("RENAME-FILE OLD:DATA,NEW:DATA");

			Assert.That(File.Exists(UserFile("RONNY", "OLD.DATA")), Is.False);
			Assert.That(File.ReadAllText(UserFile("RONNY", "NEW.DATA")), Is.EqualTo("body"));
		}

		/// <summary>
		/// COPY-FILE takes DESTINATION first, then SOURCE - the SINTRAN order (RefMan line 2031),
		/// which is the reverse of the host convention and easy to get backwards.
		/// </summary>
		[Test]
		public void CopyFile_TakesDestinationBeforeSource()
		{
			File.WriteAllText(UserFile("RONNY", "SRC.DATA"), "payload");

			RunAsRonny("COPY-FILE DST:DATA,SRC:DATA");

			Assert.That(File.ReadAllText(UserFile("RONNY", "DST.DATA")), Is.EqualTo("payload"),
				"COPY-FILE <destination>,<source> - destination first");
			Assert.That(File.Exists(UserFile("RONNY", "SRC.DATA")), Is.True, "the source must survive");
		}

		/// <summary>Copying a source that does not exist reports NO SUCH FILE NAME.</summary>
		[Test]
		public void CopyFile_MissingSource_IsReported()
		{
			string output = RunAsRonny("COPY-FILE DST:DATA,NOSUCH:DATA");

			Assert.That(output, Does.Contain(Nd500Shell.MsgNoSuchFileName));
			Assert.That(File.Exists(UserFile("RONNY", "DST.DATA")), Is.False);
		}

		// ─────────────────────────────────────────────────────────────
		// LIST-FILES / users
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// LIST-FILES shows the user's own directory and SYSTEM, displaying names SINTRAN-style
		/// as NAME:TYPE.
		/// </summary>
		[Test]
		public void ListFiles_ListsOwnDirectoryAndSystem_InSintranForm()
		{
			File.WriteAllText(UserFile("RONNY", "MINE.DATA"), "");
			File.WriteAllText(UserFile("SYSTEM", "SHARED.DOM"), "");

			string output = RunAsRonny("LIST-FILES");

			Assert.That(output, Does.Contain("MINE:DATA"), "host NAME.TYPE is shown as NAME:TYPE");
			Assert.That(output, Does.Contain("SHARED:DOM"), "SYSTEM is listed too");
			Assert.That(output, Does.Contain("(RONNY)"));
			Assert.That(output, Does.Contain("(SYSTEM)"));
		}

		/// <summary>A file spec filters the listing.</summary>
		[Test]
		public void ListFiles_FiltersByPattern()
		{
			File.WriteAllText(UserFile("RONNY", "A.DOM"), "");
			File.WriteAllText(UserFile("RONNY", "B.DATA"), "");

			string output = RunAsRonny("LIST-FILES :DOM");

			Assert.That(output, Does.Contain("A:DOM"));
			Assert.That(output, Does.Not.Contain("B:DATA"), ":DOM must exclude other types");
		}

		/// <summary>An empty directory says so rather than printing nothing.</summary>
		[Test]
		public void ListFiles_EmptyDirectory_SaysSo()
		{
			string output = RunAsRonny("LIST-FILES");

			Assert.That(output, Does.Contain("(no files)"));
		}

		/// <summary>CREATE-USER makes an upper-cased directory; LIST-USERS shows it.</summary>
		[Test]
		public void CreateUser_ThenListUsers()
		{
			string output = RunAsRonny("CREATE-USER guest", "LIST-USERS");

			Assert.That(Directory.Exists(Path.Combine(_root, "GUEST")), Is.True, "user names are upper-cased");
			Assert.That(output, Does.Contain("GUEST"));
			Assert.That(output, Does.Contain("SYSTEM"));
		}

		/// <summary>Creating a user that already exists is refused.</summary>
		[Test]
		public void CreateUser_Existing_IsRefused()
		{
			string output = RunAsRonny("CREATE-USER SYSTEM");

			Assert.That(output, Does.Contain("USER ALREADY EXISTS OR CANNOT CREATE"));
		}

		/// <summary>
		/// The file commands need a session: they are refused before LOGIN, exactly like LOGOUT.
		/// </summary>
		[Test]
		public void FileCommands_RequireLogin()
		{
			var term = new ScriptedTerminal("LIST-FILES", "EXIT");
			new Nd500Shell(term, _root).Run();

			Assert.That(term.Output, Does.Contain(Nd500Shell.MsgNotLoggedIn));
		}

		/// <summary>
		/// The file commands are reachable by abbreviation, like every other command: CREATE-FILE
		/// as CR-F, LIST-FILES as L-F.
		/// </summary>
		[Test]
		public void FileCommands_AreAbbreviable()
		{
			string output = RunAsRonny("CR-F HELLO", "L-F");

			Assert.That(File.Exists(UserFile("RONNY", "HELLO.DATA")), Is.True, "CR-F is CREATE-FILE");
			Assert.That(output, Does.Contain("HELLO:DATA"), "L-F is LIST-FILES");
		}

		/// <summary>
		/// Adding the file commands makes "C-F" AMBIGUOUS - it matches both CREATE-FILE and
		/// COPY-FILE - so the shell refuses it rather than guessing.
		/// </summary>
		/// <remarks>
		/// This is the abbreviation rule doing its job, and it is why the test above uses CR-F:
		/// "CR" is a prefix of CREATE but not of COPY. It also shows that which abbreviations are
		/// usable depends on the WHOLE command table, so adding a command can retire an
		/// abbreviation that used to work.
		/// </remarks>
		[Test]
		public void Abbreviation_CF_IsAmbiguousBetweenCreateFileAndCopyFile()
		{
			string output = RunAsRonny("C-F HELLO");

			Assert.That(output, Does.Contain(Nd500Shell.MsgAmbiguousCommand));
			Assert.That(File.Exists(UserFile("RONNY", "HELLO.DATA")), Is.False,
				"an ambiguous command must not run either candidate");
		}
	}
}
