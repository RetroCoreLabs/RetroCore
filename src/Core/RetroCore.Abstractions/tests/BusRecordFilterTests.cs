//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The filter every bus shares (<see cref="BusRecordFilter"/>), on a small bus of the test's own: events are a
    /// read or a write of a port, or an interrupt, each made by a card.
    /// </summary>
    [TestFixture]
    public class BusRecordFilterTests
    {
        private static readonly TestBus s_bus = new TestBus();

        private static BusTraceRecord In(uint port, int card) => new BusTraceRecord(1, 0, port, 0x55, BusActivityKind.IoRead, card);

        private static BusTraceRecord Out(uint port, int card) => new BusTraceRecord(1, 0, port, 0x55, BusActivityKind.IoWrite, card);

        private static BusTraceRecord Irq(uint line, int card) => new BusTraceRecord(1, 0, line, 1, BusActivityKind.Control, card);

        private static BusRecordFilter Filter(string text)
        {
            Assert.That(BusRecordFilter.TryCompile(text, s_bus, s_bus.Describe, out BusRecordFilter? filter, out string error), Is.True, error);
            return filter!;
        }

        /// <summary>
        /// No text shows everything.
        /// </summary>
        [Test]
        public void EmptyText_ShowsEverything()
        {
            BusRecordFilter filter = Filter("  ");
            Assert.That(filter.IsEmpty, Is.True);
            Assert.That(filter.Shows(In(0x60, 1)), Is.True);
            Assert.That(filter.Shows(Irq(1, 1)), Is.True);
        }

        /// <summary>
        /// A keeping term shows only what has one of its values; a range and a single number may stand together.
        /// </summary>
        [Test]
        public void KeepingTerm_ShowsOnlyItsValues()
        {
            BusRecordFilter filter = Filter("port:3F8-3FF,60");
            Assert.That(filter.Shows(In(0x3F8, 1)), Is.True);
            Assert.That(filter.Shows(Out(0x3FF, 1)), Is.True);
            Assert.That(filter.Shows(In(0x60, 1)), Is.True);
            Assert.That(filter.Shows(In(0x61, 1)), Is.False);
            Assert.That(filter.Shows(In(0x400, 1)), Is.False);
        }

        /// <summary>
        /// A term with a minus sign takes its values away and leaves the rest.
        /// </summary>
        [Test]
        public void TermWithMinus_TakesItsValuesAway()
        {
            BusRecordFilter filter = Filter("-port:60,64");
            Assert.That(filter.Shows(In(0x60, 1)), Is.False);
            Assert.That(filter.Shows(Out(0x64, 1)), Is.False);
            Assert.That(filter.Shows(In(0x3F8, 1)), Is.True);
        }

        /// <summary>
        /// Every term must agree: keep the writes, and of those take one card away.
        /// </summary>
        [Test]
        public void KeepingAndTakingAway_MustBothAgree()
        {
            BusRecordFilter filter = Filter("kind:out -card:2");
            Assert.That(filter.Shows(Out(0x3F8, 1)), Is.True);
            Assert.That(filter.Shows(Out(0x3F8, 2)), Is.False, "the card that is taken away");
            Assert.That(filter.Shows(In(0x3F8, 1)), Is.False, "not a write");
        }

        /// <summary>
        /// A field that says nothing about an event has none of the values: an interrupt has no port, so a keeping
        /// term on the port does not show it and a term that takes ports away leaves it.
        /// </summary>
        [Test]
        public void FieldTheEventDoesNotHave_HasNoneOfTheValues()
        {
            Assert.That(Filter("port:3F8").Shows(Irq(4, 1)), Is.False);
            Assert.That(Filter("-port:0-FFFF").Shows(Irq(4, 1)), Is.True);
            Assert.That(Filter("-port:0-FFFF").Shows(In(4, 1)), Is.False);
        }

        /// <summary>
        /// A name may stand for several values (io is in and out), and a field answers its other key (who is card).
        /// </summary>
        [Test]
        public void NameForSeveral_AndTheOtherKeyOfAField()
        {
            BusRecordFilter filter = Filter("kind:io who:3");
            Assert.That(filter.Shows(In(0x10, 3)), Is.True);
            Assert.That(filter.Shows(Out(0x10, 3)), Is.True);
            Assert.That(filter.Shows(Irq(5, 3)), Is.False);
            Assert.That(filter.Shows(In(0x10, 4)), Is.False);
        }

        /// <summary>
        /// A field that stands for two matches when the one or the other has the value: here either: is the port
        /// or the card. Taken away, the event goes when one of the two has the value.
        /// </summary>
        [Test]
        public void FieldThatStandsForTwo_MatchesTheOneOrTheOther()
        {
            Assert.That(Filter("either:3").Shows(In(3, 9)), Is.True, "the port");
            Assert.That(Filter("either:3").Shows(In(9, 3)), Is.True, "the card");
            Assert.That(Filter("either:3").Shows(In(9, 9)), Is.False);
            Assert.That(Filter("either:3").Shows(Irq(9, 3)), Is.True, "an interrupt has no port, but its card is 3");
            Assert.That(Filter("-either:3").Shows(In(9, 3)), Is.False);
            Assert.That(Filter("-either:3").Shows(In(9, 9)), Is.True);
        }

        /// <summary>
        /// text: looks in the words the bus says about the event, upper and lower case alike, and can take away too.
        /// </summary>
        [Test]
        public void Text_LooksInTheWordsOfTheEvent()
        {
            Assert.That(Filter("text:\"PORT 60\"").Shows(In(0x60, 1)), Is.True);
            Assert.That(Filter("text:\"PORT 60\"").Shows(In(0x61, 1)), Is.False);
            Assert.That(Filter("-text:interrupt").Shows(Irq(1, 1)), Is.False);
            Assert.That(Filter("-text:interrupt").Shows(In(0x60, 1)), Is.True);
        }

        /// <summary>
        /// A key the bus does not have, and a value the field does not take, are refused in plain words that say
        /// what is taken.
        /// </summary>
        [Test]
        public void UnknownKeyOrValue_IsRefusedWithWhatIsTaken()
        {
            Assert.That(BusRecordFilter.TryCompile("phase:1", s_bus, s_bus.Describe, out _, out string noKey), Is.False);
            Assert.That(noKey, Does.Contain("phase").And.Contain("kind:, port:, card:, either:"));

            Assert.That(BusRecordFilter.TryCompile("kind:jump", s_bus, s_bus.Describe, out _, out string noName), Is.False);
            Assert.That(noName, Does.Contain("jump").And.Contain("in, out, io, irq"));

            Assert.That(BusRecordFilter.TryCompile("port:10000", s_bus, s_bus.Describe, out _, out string tooHigh), Is.False);
            Assert.That(tooHigh, Does.Contain("0 to FFFF"));

            Assert.That(BusRecordFilter.TryCompile("text:x", s_bus, null, out _, out string noWords), Is.False);
            Assert.That(noWords, Does.Contain("text:"));
        }

        /// <summary>
        /// For recording, the keeping terms on the bus's own keys go back to the bus; the terms that take away, and a
        /// keeping term on a key that is not the bus's own, are compiled here.
        /// </summary>
        [Test]
        public void ForRecording_TheBusKeepsItsOwnKeepingTerms_AndTheRestIsCompiled()
        {
            List<BusTraceFilterTerm> written = new List<BusTraceFilterTerm>();
            Assert.That(BusTraceFilterText.TryParse("kind:out -port:60 card:1", written, out string error), Is.True, error);
            List<BusTraceFilterTerm> own = new List<BusTraceFilterTerm>();

            Assert.That(BusRecordFilter.TryCompileForRecording(written, s_bus, new[] { "kind" }, own, out BusRecordFilter? shared, out error), Is.True, error);

            Assert.That(own.Count, Is.EqualTo(1));
            Assert.That(own[0].Key, Is.EqualTo("kind"));
            Assert.That(shared, Is.Not.Null);
            Assert.That(shared!.Shows(Out(0x60, 1)), Is.False, "the port that is taken away");
            Assert.That(shared.Shows(Out(0x61, 2)), Is.False, "card: is not one of the bus's own keys, so it is kept here");
            Assert.That(shared.Shows(In(0x61, 1)), Is.True, "kind: is the bus's own business");
            Assert.That(shared.Shows(Irq(4, 1)), Is.True, "an interrupt has no port to take away");
        }

        /// <summary>
        /// With only terms for the bus's own test there is no filter for the recorder, and a bus that hands out no
        /// fields refuses a term that takes away.
        /// </summary>
        [Test]
        public void ForRecording_OnlyOwnTermsGiveNoFilter_AndABusWithoutFieldsRefusesTakingAway()
        {
            List<BusTraceFilterTerm> written = new List<BusTraceFilterTerm>();
            List<BusTraceFilterTerm> own = new List<BusTraceFilterTerm>();
            Assert.That(BusTraceFilterText.TryParse("kind:out", written, out _), Is.True);
            Assert.That(BusRecordFilter.TryCompileForRecording(written, null, new[] { "kind" }, own, out BusRecordFilter? none, out _), Is.True);
            Assert.That(none, Is.Null);
            Assert.That(own.Count, Is.EqualTo(1));

            Assert.That(BusTraceFilterText.TryParse("-kind:out", written, out _), Is.True);
            Assert.That(BusRecordFilter.TryCompileForRecording(written, null, new[] { "kind" }, own, out _, out string error), Is.False);
            Assert.That(error, Does.Contain("-kind:"));
        }

        /// <summary>
        /// The recorder does not store an event its filter does not show, and gives it no number.
        /// </summary>
        [Test]
        public void Recorder_DoesNotStoreWhatItsFilterDoesNotShow()
        {
            BusTraceRecorder recorder = new BusTraceRecorder(8) { Filter = Filter("-port:60") };
            recorder.Add(1, 0x60, 0, BusActivityKind.IoRead, 1);
            recorder.Add(2, 0x61, 0, BusActivityKind.IoRead, 1);
            recorder.Add(3, 0x60, 0, BusActivityKind.IoWrite, 1);

            Assert.That(recorder.Count, Is.EqualTo(1));
            Assert.That(recorder.Get(0).Address, Is.EqualTo(0x61));
            Assert.That(recorder.Get(0).Number, Is.EqualTo(1));
        }

        /// <summary>
        /// The filter text reader marks a term with a minus sign, and a minus sign inside a range stays a range.
        /// </summary>
        [Test]
        public void FilterText_MarksTheTermsThatTakeAway()
        {
            List<BusTraceFilterTerm> terms = new List<BusTraceFilterTerm>();
            Assert.That(BusTraceFilterText.TryParse("port:3F8-3FF -kind:irq", terms, out string error), Is.True, error);
            Assert.That(terms[0].TakesAway, Is.False);
            Assert.That(terms[0].Values[0], Is.EqualTo("3F8-3FF"));
            Assert.That(terms[1].TakesAway, Is.True);
            Assert.That(terms[1].Key, Is.EqualTo("kind"));
        }

        /// <summary>
        /// The help text names each field with its other key and what it takes.
        /// </summary>
        [Test]
        public void DescribeFields_NamesEachFieldAndItsValues()
        {
            string help = BusRecordFilter.DescribeFields(s_bus);
            Assert.That(help, Does.Contain("kind:  what happened. Takes in, out, io, irq."));
            Assert.That(help, Does.Contain("card: (also who:)"));
        }

        /// <summary>
        /// A field writes a number back as a filter takes it: the name, or hex.
        /// </summary>
        [Test]
        public void Field_WritesANumberAsTheFilterTakesIt()
        {
            Assert.That(s_bus.FilterFields[0].WriteValue(1), Is.EqualTo("out"));
            Assert.That(s_bus.FilterFields[1].WriteValue(0x3F8), Is.EqualTo("3F8"));
            Assert.That(s_bus.FilterFields[2].WriteValue(12), Is.EqualTo("12"));
        }

        // A bus with three fields: kind (in, out, irq; io for both), port (not for an interrupt), card.
        private sealed class TestBus : IBusFilterFields
        {
            private static readonly BusFilterField s_card = BusFilterField.OfDecimal("card", "the card that did it", 0, 15, "who");

            private readonly BusFilterField[] _fields =
            {
                BusFilterField.OfNames("kind", "what happened", new[]
                {
                    new BusFilterValue("in", 1L << 0, "a port is read"),
                    new BusFilterValue("out", 1L << 1, "a port is written"),
                    new BusFilterValue("io", (1L << 0) | (1L << 1), "a port is read or written"),
                    new BusFilterValue("irq", 1L << 2, "an interrupt line changes"),
                }),
                BusFilterField.OfHex("port", "the port", 0, 0xFFFF),
                s_card,
                BusFilterField.OfEither("either", "the port or the card", s_card, 1, 2),
            };

            public IReadOnlyList<BusFilterField> FilterFields => _fields;

            public long FilterFieldValue(in BusTraceRecord record, int field)
            {
                switch (field)
                {
                    case 0: return record.Kind == BusActivityKind.IoRead ? 0 : record.Kind == BusActivityKind.IoWrite ? 1 : 2;
                    case 1: return record.Kind == BusActivityKind.Control ? BusRecordFilter.NoValue : record.Address;
                    default: return record.Member;
                }
            }

            public string Describe(in BusTraceRecord record)
            {
                return record.Kind == BusActivityKind.Control ? "Interrupt line " + record.Address : "port " + record.Address.ToString("X");
            }
        }
    }
}
