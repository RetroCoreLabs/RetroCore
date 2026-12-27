//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.ND500.Shell;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Shell
{
	/// <summary>
	/// The console a MODE script is read through.
	/// </summary>
	/// <remarks>
	/// The load-bearing property is the SHARED CURSOR: the shell reads command lines from this
	/// console, and a program the script starts reads characters from the SAME position. That is
	/// what lets COMPILE-HELLO:MODE say "NC-A06" and then hand NC the three lines that follow.
	/// Give them separate cursors and the program's input stays stuck in the script reader.
	/// </remarks>
	[TestFixture]
	[Category("ND500")]
	[Category("Shell")]
	public class TestNd500ModeConsole
	{
		[Test]
		[Description("ReadLine returns script lines without their line break")]
		public void ReadLine_ReturnsLinesWithoutBreaks()
		{
			Nd500ModeConsole c = new Nd500ModeConsole("ONE\r\nTWO\r\n", null);

			Assert.That(c.ReadLine(), Is.EqualTo("ONE"));
			Assert.That(c.ReadLine(), Is.EqualTo("TWO"));
			Assert.That(c.ReadLine(), Is.Null, "past the end the script is exhausted");
		}

		[Test]
		[Description("A CRLF pair counts as ONE break, not an empty line between them")]
		public void ReadLine_CrLfPair_IsOneBreak()
		{
			Nd500ModeConsole c = new Nd500ModeConsole("A\r\nB\r\n", null);

			Assert.That(c.ReadLine(), Is.EqualTo("A"));
			Assert.That(c.ReadLine(), Is.EqualTo("B"),
				"a CRLF read as two breaks would inject a blank command line between every pair");
		}

		[Test]
		[Description("A program picks up exactly where the shell's line reader stopped")]
		public void ReadChar_ContinuesFromWhereReadLineStopped()
		{
			// This is the COMPILE-HELLO shape: one command line for the shell, then the rest of the
			// file belongs to the program that line started.
			Nd500ModeConsole c = new Nd500ModeConsole("NC-A06\r\nCHECK\r\n", null);

			Assert.That(c.ReadLine(), Is.EqualTo("NC-A06"));

			// Now read as a PROGRAM would - character at a time from the same cursor.
			Assert.That(c.ReadChar(), Is.EqualTo('C'));
			Assert.That(c.ReadChar(), Is.EqualTo('H'));
			Assert.That(c.ReadChar(), Is.EqualTo('E'));
			Assert.That(c.ReadChar(), Is.EqualTo('C'));
			Assert.That(c.ReadChar(), Is.EqualTo('K'));
		}

		[Test]
		[Description("A host LF is handed to the program as CR - SINTRAN's line break")]
		public void ReadChar_LineFeedIsReportedAsCarriageReturn()
		{
			Nd500ModeConsole c = new Nd500ModeConsole("A\nB", null);

			Assert.That(c.ReadChar(), Is.EqualTo('A'));
			Assert.That(c.ReadChar(), Is.EqualTo('\r'),
				"a program waiting for CR would never see the end of the line otherwise");
			Assert.That(c.ReadChar(), Is.EqualTo('B'));
		}

		[Test]
		[Description("End of script reads as EOF, which is what ends a program the script started")]
		public void EndOfScript_ReportsEofAndShutdown()
		{
			Nd500ModeConsole c = new Nd500ModeConsole("X", null);

			Assert.That(c.IsShutdown, Is.False, "still has input");
			Assert.That(c.ReadChar(), Is.EqualTo('X'));

			Assert.That(c.ReadChar(), Is.EqualTo(-1), "exhausted script must read as EOF");
			Assert.That(c.IsShutdown, Is.True,
				"DVINST only treats -1 as batch end when the console says it is shut down");
		}

		[Test]
		[Description("A script is NOT interactive - waiting for more input would hang at end of file")]
		public void ModeConsole_IsNotInteractive()
		{
			Nd500ModeConsole c = new Nd500ModeConsole("X", null);

			Assert.That(c.IsInteractive, Is.False,
				"an interactive console makes DVINST yield and wait; a script never gains more input by waiting");
		}

		[Test]
		[Description("MON 313B counters are always 0 - the script is not the device's input ring")]
		public void InputCounters_FollowTheMon313BContract()
		{
			// CONTRACT CHANGED 2026-08-09 (LINKER-B01 fix part 3): IBRISZ reports what is already
			// QUEUED in the terminal's input buffer, and a MODE script models a terminal being
			// typed at - nothing is queued until a read pulls it. The C emulator's script mode
			// reports 0 throughout a full LINK-HELLO run (its queued-console counter is never
			// populated by script runs). Reporting the remaining script length here sent the ND
			// LINKER down its eager "command already waiting" path and into a spin. The old
			// assertions (remaining=4, untilBreak=3) tested the buggy behaviour.
			Nd500ModeConsole c = new Nd500ModeConsole("AB\r\n", null);

			Assert.That(c.InputRemaining, Is.EqualTo(0),
				"script text is not queued terminal input - IBRISZ must see an empty ring");
			Assert.That(c.InputUntilBreak, Is.EqualTo(0),
				"nothing queued means no break queued either");

			// The read path is unaffected: the script still delivers its characters.
			Assert.That(c.IsInputAvailable(), Is.True, "reads still see the script");
			Assert.That(c.ReadChar(), Is.EqualTo('A'));
		}
	}
}
