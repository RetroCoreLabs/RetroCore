//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>The saved bus monitor filters, kept in a file of the test's own.</summary>
    [TestFixture]
    public sealed class BusFilterStoreTests
    {
        private string _folder = null!;
        private BusFilterStore _store = null!;

        /// <summary>A store on a file that is not there yet, in a folder of the test's own.</summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-busfilter-" + Path.GetRandomFileName());
            _store = new BusFilterStore(Path.Combine(_folder, "deeper", BusFilterStore.FileName));
        }

        /// <summary>Takes the test's folder away.</summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        /// <summary>
        /// A saved filter is found again by a second store on the same file, for its kind of bus only, whatever the
        /// case of the name; saving under a taken name replaces it; deleting takes it away.
        /// </summary>
        [Test]
        public void SavedFilters_AreKeptInTheFile_ForTheirKindOfBus()
        {
            Assert.That(_store.TryGet("iec", "loads", out _), Is.False, "no file yet: nothing is saved");

            Assert.That(_store.TrySave("iec", "loads", " kind:bytes -command:unlisten ", out string error), Is.True, error);
            Assert.That(_store.TrySave("isa", "loads", "kind:irq", out error), Is.True, error);
            Assert.That(_store.TrySave("iec", "errors", "text:\"READ ERROR\"", out error), Is.True, error);

            BusFilterStore second = new BusFilterStore(_store.FilePath);
            Assert.That(second.TryGet("IEC", "Loads", out string text), Is.True);
            Assert.That(text, Is.EqualTo("kind:bytes -command:unlisten"));
            Assert.That(second.TryGet("isa", "loads", out text), Is.True);
            Assert.That(text, Is.EqualTo("kind:irq"));
            Assert.That(second.TryGet("scsi", "loads", out _), Is.False);

            Assert.That(second.TrySave("iec", "LOADS", "kind:lines", out error), Is.True, error);
            List<BusSavedFilter> iec = new List<BusSavedFilter>();
            _store.List("iec", iec);
            Assert.That(iec, Has.Count.EqualTo(2), "saving under a taken name replaces");
            Assert.That(iec[0].Text, Is.EqualTo("kind:lines"));
            Assert.That(iec[1].Name, Is.EqualTo("errors"));
            Assert.That(iec[1].Text, Is.EqualTo("text:\"READ ERROR\""));
            List<BusSavedFilter> all = new List<BusSavedFilter>();
            _store.List(null, all);
            Assert.That(all, Has.Count.EqualTo(3));

            Assert.That(_store.TryDelete("iec", "loads", out error), Is.True, error);
            Assert.That(_store.TryDelete("iec", "loads", out error), Is.False);
            Assert.That(error, Is.Empty, "not there is no fault of the file");
            Assert.That(second.TryGet("iec", "loads", out _), Is.False);
            Assert.That(second.TryGet("isa", "loads", out _), Is.True, "the other kind's filter of the same name stays");
        }

        /// <summary>A name that is not one plain word, and an empty filter, are refused in plain words.</summary>
        /// <param name="name">The name.</param>
        /// <param name="text">The filter.</param>
        /// <param name="expected">Words of the refusal.</param>
        [TestCase("two words", "kind:irq", "letters, digits")]
        [TestCase("", "kind:irq", "letters, digits")]
        [TestCase("a\tb", "kind:irq", "letters, digits")]
        [TestCase("fine", "   ", "no filter to save")]
        public void ABadNameOrAnEmptyFilter_IsRefused(string name, string text, string expected)
        {
            Assert.That(_store.TrySave("isa", name, text, out string error), Is.False);

            Assert.That(error, Does.Contain(expected));
            Assert.That(File.Exists(_store.FilePath), Is.False, "nothing was written");
        }
    }
}
