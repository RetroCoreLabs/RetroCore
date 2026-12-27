//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Machines.ND500.Shell;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Shell
{
	/// <summary>
	/// Phase 1 coverage for the ND-500 SINTRAN-flavoured shell: the abbreviation rule, tokenising,
	/// dispatch and the login gate.
	///
	/// These run headlessly - no CPU, no machine - because the shell core is deliberately bound
	/// only to <see cref="INd500ShellTerminal"/>.
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Shell")]
	public class TestNd500Shell
	{
		/// <summary>A terminal that replays scripted input and records everything written.</summary>
		private sealed class ScriptedTerminal : INd500ShellTerminal
		{
			private readonly Queue<string> _input = new Queue<string>();
			private readonly StringBuilder _output = new StringBuilder();

			public ScriptedTerminal(params string[] lines)
			{
				for (int i = 0; i < lines.Length; i++) _input.Enqueue(lines[i]);
			}

			/// <summary>Everything the shell has written, prompts included.</summary>
			public string Output => _output.ToString();

			public void Write(string text) => _output.Append(text);

			public void WriteLine(string text) => _output.Append(text).Append('\n');

			/// <summary>Returns null once the script is exhausted, which ends the session.</summary>
			public string ReadLine() => _input.Count > 0 ? _input.Dequeue() : null;
		}

		// ─────────────────────────────────────────────────────────────
		// The hyphen-word abbreviation rule (ND-60.132.03 lines 1044-1052)
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// Every abbreviation word must be a prefix of the corresponding command word.
		/// </summary>
		[TestCase("LIST-FILES", ExpectedResult = true, TestName = "Abbrev_FullName")]
		[TestCase("L-FIL", ExpectedResult = true, TestName = "Abbrev_ManualExample_L_FIL")]
		[TestCase("LI-FI", ExpectedResult = true, TestName = "Abbrev_ManualExample_LI_FI")]
		[TestCase("L-F", ExpectedResult = true, TestName = "Abbrev_SingleLetterPerWord")]
		[TestCase("LIST", ExpectedResult = true, TestName = "Abbrev_FewerWordsIsAllowed")]
		[TestCase("list-files", ExpectedResult = true, TestName = "Abbrev_IsCaseInsensitive")]
		[TestCase("LISTX-FILES", ExpectedResult = false, TestName = "Abbrev_WordLongerThanName")]
		[TestCase("L-FILES-X", ExpectedResult = false, TestName = "Abbrev_MoreWordsThanName")]
		[TestCase("F-LIST", ExpectedResult = false, TestName = "Abbrev_WordsOutOfOrder")]
		[TestCase("", ExpectedResult = false, TestName = "Abbrev_Empty")]
		public bool CommandMatches_FollowsHyphenWordPrefixRule(string abbrev)
		{
			return Nd500Shell.CommandMatches(abbrev, "LIST-FILES");
		}

		/// <summary>
		/// Empty abbreviation words are ASYMMETRIC: a LEADING one matches, a TRAILING one does not.
		/// "-FILES" matches LIST-FILES, but "LIST-" does not.
		/// </summary>
		/// <remarks>
		/// Locked in deliberately, and it is a quirk rather than an intended feature. It falls out
		/// of where the empty-word guard sits: the check happens at the TOP of each word iteration,
		/// so a leading "" is consumed as a zero-length prefix of LIST before the guard is reached,
		/// while a trailing "" starts a fresh iteration and is rejected. nd500x's cmd_matches has
		/// the guard in the same place and behaves identically, and the two implementations must
		/// agree - change this only if the C changes.
		/// </remarks>
		[Test]
		public void CommandMatches_EmptyAbbreviationWord_IsAsymmetric()
		{
			Assert.That(Nd500Shell.CommandMatches("-FILES", "LIST-FILES"), Is.True,
				"a leading empty word is a zero-length prefix of the first command word");
			Assert.That(Nd500Shell.CommandMatches("LIST-", "LIST-FILES"), Is.False,
				"a trailing empty word starts a new iteration and hits the empty-word guard");
		}

		/// <summary>
		/// The rule is per-word, so a prefix of the WHOLE string is not automatically a match:
		/// "LIST-F" is fine but "LISTF" is not, because it never reaches the second word.
		/// </summary>
		[Test]
		public void CommandMatches_DoesNotIgnoreHyphens()
		{
			Assert.That(Nd500Shell.CommandMatches("LIST-F", "LIST-FILES"), Is.True);
			Assert.That(Nd500Shell.CommandMatches("LISTF", "LIST-FILES"), Is.False);
		}

		// ─────────────────────────────────────────────────────────────
		// Tokenising - comma is a separator, like whitespace
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// SINTRAN treats the comma as a separator, so "SET-TERMINAL-TYPE TERM,6" and
		/// "... TERM 6" tokenise identically.
		/// </summary>
		[Test]
		public void Tokenise_TreatsCommaAsSeparator()
		{
			string[] withComma = Nd500Shell.Tokenise("SET-TERMINAL-TYPE TERM,6");
			string[] withSpace = Nd500Shell.Tokenise("SET-TERMINAL-TYPE TERM 6");

			Assert.That(withComma, Is.EqualTo(new[] { "SET-TERMINAL-TYPE", "TERM", "6" }));
			Assert.That(withSpace, Is.EqualTo(withComma));
		}

		/// <summary>Runs of separators collapse, and a blank line yields no tokens.</summary>
		[Test]
		public void Tokenise_CollapsesRunsAndHandlesBlank()
		{
			Assert.That(Nd500Shell.Tokenise("  LOGIN ,,  SYSTEM  "), Is.EqualTo(new[] { "LOGIN", "SYSTEM" }));
			Assert.That(Nd500Shell.Tokenise("   ").Length, Is.EqualTo(0));
			Assert.That(Nd500Shell.Tokenise("").Length, Is.EqualTo(0));
		}

		// ─────────────────────────────────────────────────────────────
		// Dispatch, prompt and the login gate
		// ─────────────────────────────────────────────────────────────

		/// <summary>The shell prompts with "@" before each command line.</summary>
		[Test]
		public void Run_WritesTheAtPrompt()
		{
			var term = new ScriptedTerminal("EXIT");
			new Nd500Shell(term).Run();

			Assert.That(term.Output, Does.StartWith("@"), "SINTRAN prompts with @");
		}

		/// <summary>EXIT stops the loop.</summary>
		[Test]
		public void Exit_StopsTheShell()
		{
			var term = new ScriptedTerminal("EXIT");
			var shell = new Nd500Shell(term);

			shell.Run();

			Assert.That(shell.IsRunning, Is.False);
		}

		/// <summary>
		/// End of input ends the session too - a telnet client disconnecting must not spin the REPL.
		/// </summary>
		[Test]
		public void EndOfInput_EndsTheSession()
		{
			var term = new ScriptedTerminal();   // nothing to read at all
			var shell = new Nd500Shell(term);

			shell.Run();

			Assert.That(shell.IsRunning, Is.False);
		}

		/// <summary>LOGIN upper-cases the user name, as SINTRAN does.</summary>
		[Test]
		public void Login_SetsAndUpperCasesTheUser()
		{
			var term = new ScriptedTerminal("LOGIN ronny", "EXIT");
			var shell = new Nd500Shell(term);

			shell.Run();

			Assert.That(shell.IsLoggedIn, Is.True);
			Assert.That(shell.CurrentUser, Is.EqualTo("RONNY"));
			Assert.That(term.Output, Does.Contain("User RONNY logged in."));
		}

		/// <summary>A command needing a session is refused before LOGIN.</summary>
		[Test]
		public void CommandNeedingLogin_IsRefusedBeforeLogin()
		{
			var term = new ScriptedTerminal("LOGOUT", "EXIT");
			new Nd500Shell(term).Run();

			Assert.That(term.Output, Does.Contain(Nd500Shell.MsgNotLoggedIn));
		}

		/// <summary>LOGOUT clears the session and reports SINTRAN's "-- EXIT --".</summary>
		[Test]
		public void Logout_ClearsTheSession()
		{
			var term = new ScriptedTerminal("LOGIN SYSTEM", "LOGOUT", "EXIT");
			var shell = new Nd500Shell(term);

			shell.Run();

			Assert.That(shell.IsLoggedIn, Is.False);
			Assert.That(term.Output, Does.Contain("-- EXIT --"));
		}

		/// <summary>
		/// An unknown verb is treated as a domain name; with no domain runner yet - and for any name
		/// that does not resolve - that is NO SUCH COMMAND OR DOMAIN.
		/// </summary>
		[Test]
		public void UnknownVerb_ReportsNoSuchCommandOrDomain()
		{
			var term = new ScriptedTerminal("LOGIN SYSTEM", "NOSUCHTHING", "EXIT");
			new Nd500Shell(term).Run();

			Assert.That(term.Output, Does.Contain(Nd500Shell.MsgNoSuchCommandOrDomain));
		}

		/// <summary>
		/// An unknown verb before LOGIN reports the login gate, not "no such command" - the shell
		/// will not even try to resolve a domain without a session.
		/// </summary>
		[Test]
		public void UnknownVerb_BeforeLogin_ReportsLoginGate()
		{
			var term = new ScriptedTerminal("NOSUCHTHING", "EXIT");
			new Nd500Shell(term).Run();

			Assert.That(term.Output, Does.Contain(Nd500Shell.MsgNotLoggedIn));
			Assert.That(term.Output, Does.Not.Contain(Nd500Shell.MsgNoSuchCommandOrDomain));
		}

		/// <summary>
		/// An abbreviation matching more than one command is AMBIGUOUS COMMAND - the shell never
		/// guesses. "LO" matches both LOGIN and LOGOUT.
		/// </summary>
		[Test]
		public void AmbiguousAbbreviation_IsRejected()
		{
			var term = new ScriptedTerminal("LO", "EXIT");
			new Nd500Shell(term).Run();

			Assert.That(term.Output, Does.Contain(Nd500Shell.MsgAmbiguousCommand));
		}

		/// <summary>
		/// The ambiguity check runs BEFORE the login gate, so an ambiguous verb reports ambiguity
		/// rather than the login message.
		/// </summary>
		[Test]
		public void AmbiguousAbbreviation_ReportedEvenWhenNotLoggedIn()
		{
			var term = new ScriptedTerminal("LO", "EXIT");
			new Nd500Shell(term).Run();

			Assert.That(term.Output, Does.Contain(Nd500Shell.MsgAmbiguousCommand));
			Assert.That(term.Output, Does.Not.Contain(Nd500Shell.MsgNotLoggedIn));
		}

		/// <summary>An unambiguous abbreviation reaches its command.</summary>
		[Test]
		public void UnambiguousAbbreviation_RunsTheCommand()
		{
			var term = new ScriptedTerminal("LOGI ronny", "EXIT");
			var shell = new Nd500Shell(term);

			shell.Run();

			Assert.That(shell.CurrentUser, Is.EqualTo("RONNY"), "LOGI is a unique abbreviation of LOGIN");
		}

		/// <summary>Blank lines are ignored, not treated as an empty command.</summary>
		[Test]
		public void BlankLine_IsIgnored()
		{
			var term = new ScriptedTerminal("", "   ", "EXIT");
			new Nd500Shell(term).Run();

			Assert.That(term.Output, Does.Not.Contain(Nd500Shell.MsgNoSuchCommandOrDomain));
			Assert.That(term.Output, Does.Not.Contain(Nd500Shell.MsgAmbiguousCommand));
		}

		/// <summary>HELP lists the command table; HELP &lt;command&gt; narrows it.</summary>
		[Test]
		public void Help_ListsCommands_AndNarrowsWithAnArgument()
		{
			var all = new ScriptedTerminal("HELP", "EXIT");
			new Nd500Shell(all).Run();
			Assert.That(all.Output, Does.Contain("LOGIN"));
			Assert.That(all.Output, Does.Contain("EXIT"));

			var one = new ScriptedTerminal("HELP LOGIN", "EXIT");
			new Nd500Shell(one).Run();
			Assert.That(one.Output, Does.Contain("LOGIN <user>"));
			Assert.That(one.Output, Does.Not.Contain("EXIT - leave the emulator"));
		}

		/// <summary>HELP for something that is not a command says so.</summary>
		[Test]
		public void Help_UnknownCommand_ReportsNoSuchCommand()
		{
			var term = new ScriptedTerminal("HELP NOSUCHTHING", "EXIT");
			new Nd500Shell(term).Run();

			Assert.That(term.Output, Does.Contain(Nd500Shell.MsgNoSuchCommandOrDomain));
		}
	}
}
