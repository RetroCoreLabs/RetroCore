//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests.TestPrograms
{
    /// <summary>
    /// How the test programs are sorted into sets. Runs without the programs themselves.
    /// </summary>
    [TestFixture]
    public class C64ProgramListsTests
    {
        private string _folder = string.Empty;

        /// <summary>Makes an empty folder for the lists of one test.</summary>
        [SetUp]
        public void MakeFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "c64-program-lists-" + TestContext.CurrentContext.Test.ID);
            Directory.CreateDirectory(_folder);
        }

        /// <summary>Removes the folder.</summary>
        [TearDown]
        public void RemoveFolder() => Directory.Delete(_folder, true);

        private C64ProgramLists Lists(string failing, string wrong, string delays = "", string drives = "")
        {
            File.WriteAllText(Path.Combine(_folder, "failing-programs.tsv"), failing);
            File.WriteAllText(Path.Combine(_folder, "wrong-pictures.tsv"), wrong);
            File.WriteAllText(Path.Combine(_folder, "start-delays.tsv"), delays);
            File.WriteAllText(Path.Combine(_folder, "real-drives.tsv"), drives);
            return new C64ProgramLists(_folder);
        }

        /// <summary>A program is in the set of the list that names it, and otherwise in the passing set.</summary>
        [Test]
        public void Program_IsInTheSetOfTheListThatNamesIt()
        {
            C64ProgramLists lists = Lists("# text\na.prg\tno drive\n", "b.prg\t10\t4\t7\tphoto\nb.prg\t11\t0\t0\tphoto\n");
            Assert.That(lists.CategoryOf("a.prg"), Is.EqualTo(C64ProgramLists.Failing));
            Assert.That(lists.CategoryOf("b.prg"), Is.EqualTo(C64ProgramLists.WrongPicture));
            Assert.That(lists.WrongDotsOf("b.prg"), Is.EqualTo(new[]
            {
                new C64ProgramLists.DotRange(10, 4, 7),
                new C64ProgramLists.DotRange(11, 0, 0),
            }));
            Assert.That(lists.CategoryOf("c.prg"), Is.EqualTo(C64ProgramLists.Passing));
            Assert.That(lists.WrongDotsOf("c.prg"), Is.Empty);
        }

        /// <summary>One row can leave the same dots out of several lines.</summary>
        [Test]
        public void WrongDots_OfSeveralLines_AreReadFromOneRow()
        {
            C64ProgramLists lists = Lists("", "b.prg\t10-12\t4\t7\tphoto\n");
            Assert.That(lists.WrongDotsOf("b.prg"), Is.EqualTo(new[]
            {
                new C64ProgramLists.DotRange(10, 4, 7),
                new C64ProgramLists.DotRange(11, 4, 7),
                new C64ProgramLists.DotRange(12, 4, 7),
            }));
        }

        /// <summary>A line without a reason, or a program in both lists, is refused.</summary>
        [Test]
        public void List_WithoutAReasonOrInBoth_IsRefused()
        {
            Assert.That(() => Lists("a.prg\n", ""), Throws.TypeOf<InvalidDataException>());
            Assert.That(() => Lists("", "a.prg\t1\t2\t3\t \n"), Throws.TypeOf<InvalidDataException>());
            Assert.That(() => Lists("a.prg\tx\n", "a.prg\t1\t2\t3\tx\n"), Throws.TypeOf<InvalidDataException>());
        }

        /// <summary>A program waits at the prompt for the time in its list, and otherwise not at all.</summary>
        [Test]
        public void StartDelay_IsReadFromItsList()
        {
            C64ProgramLists lists = Lists("", "", "a.prg\t1200\tluck\n");
            Assert.That(lists.StartDelayOf("a.prg"), Is.EqualTo(1200));
            Assert.That(lists.StartDelayOf("b.prg"), Is.Zero);
            Assert.That(lists.CategoryOf("a.prg"), Is.EqualTo(C64ProgramLists.Passing));
        }

        /// <summary>A program gets the drive in its list, and otherwise none.</summary>
        [Test]
        public void RealDrive_IsReadFromItsList()
        {
            C64ProgramLists lists = Lists("", "", drives: "a.prg\tlle1581\tits own code in the drive\n");
            Assert.That(lists.RealDriveOf("a.prg"), Is.EqualTo("lle1581"));
            Assert.That(lists.RealDriveOf("b.prg"), Is.Empty);
            Assert.That(lists.CategoryOf("a.prg"), Is.EqualTo(C64ProgramLists.Passing));
        }

        /// <summary>The lists of the repository can be read.</summary>
        [Test]
        public void ListsOfTheRepository_CanBeRead()
        {
            C64ProgramLists lists = new C64ProgramLists(C64TestProgramTests.ListFolder);
            Assert.That(lists.Names(), Is.Not.Empty);
        }

        /// <summary>Dots in the list are not compared; the dots beside them are.</summary>
        [Test]
        public void WrongDots_AreLeftOut_TheOthersAreCompared()
        {
            uint[] palette = new uint[16];
            for (uint i = 0; i < 16; i++) palette[i] = i;
            C64ColourPicture reference = C64ColourPicture.FromFrameBuffer(new uint[] { 0, 0, 0, 0, 0, 0, 0, 0 }, 4, palette);
            C64ColourPicture picture = C64ColourPicture.FromFrameBuffer(new uint[] { 0, 0, 0, 0, 1, 1, 1, 0 }, 4, palette);
            C64ProgramLists.DotRange[] leftOut = { new C64ProgramLists.DotRange(1, 1, 2) };
            Assert.That(picture.CountDifferences(reference, 0, 0, leftOut, out string first), Is.EqualTo(1));
            Assert.That(first, Does.StartWith("x 0 y 1:"));
        }
    }
}
