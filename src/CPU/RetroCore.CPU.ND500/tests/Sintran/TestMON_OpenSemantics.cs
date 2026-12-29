//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// The SINTRAN rules for what an OPEN may and may not create, and how an abbreviated name
	/// resolves.
	/// </summary>
	/// <remarks>
	/// <para>
	/// These are byte-verified rules from the GCFIL/CROBJ/GFILI resolver (carve 006-S3FS), not
	/// choices:
	/// </para>
	/// <list type="bullet">
	/// <item><description>
	/// A QUOTED name creates the file when it is absent, and reports 076B "File already exists" when
	/// it is present. It NEVER truncates.
	/// </description></item>
	/// <item><description>
	/// An UNQUOTED name is lookup-only. Missing means 056B for EVERY access code - SINTRAN III has
	/// no write-open-creates.
	/// </description></item>
	/// <item><description>
	/// A lookup may be ABBREVIATED, resolved by the COMPS rules against the own directory and then
	/// (SYSTEM). Two matches is 057B "ambiguous", not a silent pick.
	/// </description></item>
	/// </list>
	/// <para>
	/// This exercises OpenFileTable directly rather than through a CALLG. The dispatch path is
	/// already covered elsewhere; what matters here is the file-system rule, and driving it directly
	/// makes each case one readable line instead of a page of assembled monitor calls.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("MonitorCalls")]
	public class TestMON_OpenSemantics
	{
		private string _root;
		private OpenFileTable _table;

		/// <summary>Decimal -46 = 056B "No such file name", returned negated as a sentinel.</summary>
		private const int ErrNoSuchFileName = -46;

		/// <summary>Decimal -47 = 057B "Ambiguous file name".</summary>
		private const int ErrAmbiguous = -47;

		/// <summary>Decimal -62 = 076B "File already exists".</summary>
		private const int ErrAlreadyExists = -62;

		[SetUp]
		public void Setup()
		{
			_root = Path.Combine(Path.GetTempPath(), "RetroCoreOpenSem_" + TestContext.CurrentContext.Test.ID);
			Directory.CreateDirectory(Path.Combine(_root, SintranPath.DefaultUser));
			Directory.CreateDirectory(Path.Combine(_root, "SYSTEM"));

			_table = new OpenFileTable();
			_table.BaseDirectory = _root;
		}

		[TearDown]
		public void TearDown()
		{
			if (_table != null) _table.Reset();
			_table = null;

			try
			{
				if (_root != null && Directory.Exists(_root)) Directory.Delete(_root, true);
			}
			catch (IOException)
			{
			}
		}

		/// <summary>Write a file into the caller's own user directory.</summary>
		private string GiveOwnFile(string name, string type, byte[] contents)
		{
			string path = SintranPath.TranslateToHost(name, type, _root, SintranPath.DefaultUser);
			SintranPath.EnsureParentDirectory(path);
			File.WriteAllBytes(path, contents);
			return path;
		}

		/// <summary>Write a file into the (SYSTEM) directory.</summary>
		private string GiveSystemFile(string baseName, byte[] contents)
		{
			string path = Path.Combine(_root, "SYSTEM", baseName);
			File.WriteAllBytes(path, contents);
			return path;
		}

		// ─────────────────────────────────────────────────────────────
		// An unquoted name never creates
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// A plain write-open of a name that does not exist is refused, for every writable mode.
		/// </summary>
		/// <remarks>
		/// SINTRAN III has NO write-open-creates. This used to create the file, which the C calls
		/// out as "a non-standard auto-create-on-write that diverged from real hardware": a program
		/// that mistyped a name got a new empty file instead of 056B, and never learnt it was wrong.
		/// </remarks>
		[TestCase(FileAccessMode.SequentialWrite, TestName = "UnquotedOpen_SequentialWrite_DoesNotCreate")]
		[TestCase(FileAccessMode.RandomReadWrite, TestName = "UnquotedOpen_RandomReadWrite_DoesNotCreate")]
		[TestCase(FileAccessMode.SequentialReadWrite, TestName = "UnquotedOpen_SequentialReadWrite_DoesNotCreate")]
		[TestCase(FileAccessMode.SequentialWriteAppend, TestName = "UnquotedOpen_Append_DoesNotCreate")]
		public void UnquotedOpen_OfAMissingFile_IsRefusedAndCreatesNothing(FileAccessMode mode)
		{
			int result = _table.Open("NOSUCH", "DATA", mode, 0);

			Assert.That(result, Is.EqualTo(ErrNoSuchFileName),
				$"A write-open ({mode}) of a missing UNQUOTED name must report 056B, not create the file");
			Assert.That(File.Exists(SintranPath.TranslateToHost("NOSUCH", "DATA", _root, SintranPath.DefaultUser)), Is.False,
				"Nothing may be created: SINTRAN III has no write-open-creates");
		}

		/// <summary>An unquoted open of a file that IS there works normally.</summary>
		[Test]
		public void UnquotedOpen_OfAnExistingFile_Succeeds()
		{
			GiveOwnFile("REAL", "DATA", new byte[] { 1, 2, 3 });

			int result = _table.Open("REAL", "DATA", FileAccessMode.SequentialRead, 0);

			Assert.That(result, Is.GreaterThanOrEqualTo(64),
				"An existing file must open and return a mass-storage file number");
		}

		// ─────────────────────────────────────────────────────────────
		// A quoted name creates, but never over the top of a file
		// ─────────────────────────────────────────────────────────────

		/// <summary>A quoted name creates the file when it is absent.</summary>
		/// <remarks>
		/// ND-60.128.5: "If the file does not exist, it is created by giving the name in quotes."
		/// This is how PLANC opens its result file and how the ND linker opens a new domain.
		/// </remarks>
		[Test]
		public void QuotedOpen_OfAMissingFile_CreatesIt()
		{
			string path = SintranPath.TranslateToHost("MADE", "DATA", _root, SintranPath.DefaultUser);
			Assert.That(File.Exists(path), Is.False, "Setup check: the file must not exist yet");

			int result = _table.Open("\"MADE\"", "DATA", FileAccessMode.SequentialWrite, 0);

			Assert.That(result, Is.GreaterThanOrEqualTo(64), "A quoted open of a missing file must create it and succeed");
			Assert.That(File.Exists(path), Is.True, "The file must actually be on disk");
		}

		/// <summary>
		/// A quoted name whose file ALREADY exists is refused - and the existing contents survive.
		/// </summary>
		/// <remarks>
		/// This is the one that destroyed data. CROBJ never truncates or overwrites; it reports 076B
		/// and stops. The previous behaviour opened the file with FileMode.Create and emptied it, so
		/// a caller quoting a name to be safe got the opposite of what it asked for.
		/// </remarks>
		[Test]
		public void QuotedOpen_OfAnExistingFile_IsRefusedAndLeavesItIntact()
		{
			byte[] original = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };
			string path = GiveOwnFile("KEEP", "DATA", original);

			int result = _table.Open("\"KEEP\"", "DATA", FileAccessMode.SequentialWrite, 0);

			Assert.That(result, Is.EqualTo(ErrAlreadyExists),
				"A quoted open of an existing file must report 076B File already exists");
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(original),
				"The file must be untouched - truncating it here is silent data loss");
		}

		// ─────────────────────────────────────────────────────────────
		// Abbreviated lookups
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// An abbreviated name resolves to the versioned file on disk.
		/// </summary>
		/// <remarks>
		/// The real case: the ND-500 LINKER asks for DDBTABLES-G:VTM and the file is
		/// DDBTABLES-G06.VTM. Without this it walked the whole alphabet, failed every open and hung.
		/// </remarks>
		[Test]
		public void AbbreviatedName_ResolvesToTheVersionedFile()
		{
			GiveOwnFile("DDBTABLES-G06", "VTM", new byte[] { 1 });

			int result = _table.Open("DDBTABLES-G", "VTM", FileAccessMode.RandomRead, 0);

			Assert.That(result, Is.GreaterThanOrEqualTo(64),
				"DDBTABLES-G must resolve to the stored DDBTABLES-G06 - the caller never types the version");
		}

		/// <summary>An abbreviation that matches a file in (SYSTEM) resolves there too.</summary>
		/// <remarks>
		/// Both halves are needed together: the tool names no user AND abbreviates the name, and the
		/// file lives in (SYSTEM). Either half alone leaves it unfound.
		/// </remarks>
		[Test]
		public void AbbreviatedName_ResolvesInSystemWhenNotInOwnDirectory()
		{
			GiveSystemFile("DDBTABLES-G06.VTM", new byte[] { 1 });

			int result = _table.Open("DDBTABLES-G", "VTM", FileAccessMode.RandomRead, 0);

			Assert.That(result, Is.GreaterThanOrEqualTo(64),
				"An abbreviated name not in the own directory must be retried under (SYSTEM)");
		}

		/// <summary>Two files matching one abbreviation is an ERROR, not a coin toss.</summary>
		/// <remarks>
		/// 057B "Ambiguous file name". Picking one silently would make which file a program opened
		/// depend on directory order.
		/// </remarks>
		[Test]
		public void AbbreviatedName_MatchingTwoFiles_IsAmbiguous()
		{
			GiveOwnFile("REPORT-A", "DATA", new byte[] { 1 });
			GiveOwnFile("REPORT-B", "DATA", new byte[] { 2 });

			int result = _table.Open("REPORT", "DATA", FileAccessMode.RandomRead, 0);

			Assert.That(result, Is.EqualTo(ErrAmbiguous),
				"Two matches must report 057B Ambiguous file name rather than silently picking one");
		}

		/// <summary>
		/// An EXACT match wins outright even when other files share the prefix.
		/// </summary>
		/// <remarks>
		/// The scan stops on an exact name-and-type match, so DDBTABLES-G is not ambiguous merely
		/// because DDBTABLES-G06 also exists. Without that rule the common case would be unusable.
		/// </remarks>
		[Test]
		public void AbbreviatedName_ExactMatchWinsOverALongerPrefixMatch()
		{
			GiveOwnFile("REPORT", "DATA", new byte[] { 1 });
			GiveOwnFile("REPORT-OLD", "DATA", new byte[] { 2 });

			int result = _table.Open("REPORT", "DATA", FileAccessMode.RandomRead, 0);

			Assert.That(result, Is.GreaterThanOrEqualTo(64),
				"An exact match must win outright - it is not ambiguous just because a longer name shares the prefix");
		}

		/// <summary>
		/// An explicit (USER) prefix searches ONLY that directory - no SYSTEM fallback.
		/// </summary>
		/// <remarks>
		/// GFILI zeroes its fallback gate when the spec starts with '('. Falling back anyway would
		/// let a name that explicitly said "mine" quietly open somebody else's file.
		/// </remarks>
		[Test]
		public void ExplicitUserPrefix_DoesNotFallBackToSystem()
		{
			GiveSystemFile("ONLYSYS.DATA", new byte[] { 1 });

			int result = _table.Open("(GUEST)ONLYSYS", "DATA", FileAccessMode.RandomRead, 0);

			Assert.That(result, Is.EqualTo(ErrNoSuchFileName),
				"A named user means that directory and no other - the SYSTEM copy must stay invisible");
		}

		// ─────────────────────────────────────────────────────────────
		// Sequential-write (access 0): open must NOT truncate, CLOSE must
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// Opening an existing file for sequential write must leave it alone. This is the
		/// data-loss bug: access 0 mapped to FileMode.Create, which truncated the file the
		/// moment it was opened, so a program that opened its output and then aborted
		/// destroyed whatever was there.
		/// </summary>
		/// <remarks>
		/// Real SINTRAN does not touch the object entry at open. SOFT@066123B copies the
		/// stored max byte pointer into the in-core datafield and, for access 0 alone,
		/// overwrites that datafield word with -1 at 066374B. Nothing reaches the disk until
		/// FCL2@070132B writes it back at close (071311B-071314B). Carve write-up: NDInsight
		/// SINTRAN/ND500/nd-500-mon/CARVE-ANSWER-FOUR-OPEN-QUESTIONS-2026-08-17.md, Q4.
		/// </remarks>
		[Test]
		public void SequentialWriteOpen_DoesNotTruncateAtOpen()
		{
			string path = GiveOwnFile("KEEPME", "DATA", new byte[500]);

			int fileNo = _table.Open("KEEPME", "DATA", FileAccessMode.SequentialWrite, 0);
			Assert.That(fileNo, Is.GreaterThanOrEqualTo(64), "the open itself must succeed");

			Assert.That(new FileInfo(path).Length, Is.EqualTo(500),
				"opening for sequential write must not shorten the file - a process killed here loses nothing");
		}

		/// <summary>
		/// ...but CLOSE applies the session length, so a program that writes fewer bytes than
		/// the file held leaves it that much shorter. The old tail is not SINTRAN's to keep.
		/// </summary>
		[Test]
		public void SequentialWriteClose_TruncatesToWhatWasWritten()
		{
			string path = GiveOwnFile("SHORTER", "DATA", new byte[500]);

			int fileNo = _table.Open("SHORTER", "DATA", FileAccessMode.SequentialWrite, 0);
			Assert.That(fileNo, Is.GreaterThanOrEqualTo(64));

			for (int i = 0; i < 10; i++)
			{
				Assert.That(_table.WriteByte(fileNo, (byte)('A' + i)), Is.EqualTo(0), "each write succeeds");
			}

			_table.Close(fileNo);

			Assert.That(new FileInfo(path).Length, Is.EqualTo(10),
				"close must shorten the file to the 10 bytes this session wrote");
		}

		/// <summary>
		/// A sequential-write open that writes NOTHING leaves an empty file. This is the case
		/// that surprises people, so it is asserted rather than left implied.
		/// </summary>
		[Test]
		public void SequentialWriteClose_WithNoWrites_EmptiesTheFile()
		{
			string path = GiveOwnFile("NOWRITE", "DATA", new byte[4096]);

			int fileNo = _table.Open("NOWRITE", "DATA", FileAccessMode.SequentialWrite, 0);
			Assert.That(fileNo, Is.GreaterThanOrEqualTo(64));
			_table.Close(fileNo);

			Assert.That(new FileInfo(path).Length, Is.EqualTo(0),
				"a write-open that wrote nothing leaves an empty file");
		}

		/// <summary>
		/// Every other access code leaves the length alone - only access 0 resets the session
		/// max byte pointer.
		/// </summary>
		[Test]
		public void ReadOpen_NeverTruncates()
		{
			string path = GiveOwnFile("READONLY", "DATA", new byte[777]);

			int fileNo = _table.Open("READONLY", "DATA", FileAccessMode.SequentialRead, 0);
			Assert.That(fileNo, Is.GreaterThanOrEqualTo(64));
			_table.Close(fileNo);

			Assert.That(new FileInfo(path).Length, Is.EqualTo(777),
				"a read-open must leave the stored length untouched");
		}

		/// <summary>
		/// A segment-mapped file is exempt. Its bytes reach the host path through the segment
		/// write-back, which never advances CurrentPosition, so the session length says nothing
		/// about the real length - applying it would discard a whole linked domain.
		/// </summary>
		[Test]
		public void SegmentMappedFile_IsNotTruncatedByTheSessionLength()
		{
			string path = GiveOwnFile("SEGMAP", "DATA", new byte[2048]);

			int fileNo = _table.Open("SEGMAP", "DATA", FileAccessMode.SequentialWrite, 0);
			Assert.That(fileNo, Is.GreaterThanOrEqualTo(64));

			OpenFileEntry entry = _table.Get(fileNo);
			entry.MappedAsSegment = true;
			entry.MappedSegmentNo = 11;

			_table.Close(fileNo);

			Assert.That(new FileInfo(path).Length, Is.EqualTo(2048),
				"a segment-mapped file must keep its length - the write-back owns those bytes");
		}
	}
}
