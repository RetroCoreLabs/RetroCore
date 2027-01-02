//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>Changing a bus monitor filter one clicked term at a time.</summary>
    [TestFixture]
    public sealed class BusFilterEditTests
    {
        /// <summary>
        /// A term joins the filter: as a new term, as one more value of a term with the same key and sign, and
        /// by leaving the term of the other sign first.
        /// </summary>
        /// <param name="text">The filter before.</param>
        /// <param name="term">The term clicked.</param>
        /// <param name="expected">The filter after.</param>
        [TestCase("", "kind:bytes", "kind:bytes")]
        [TestCase(null, "-kind:bytes", "-kind:bytes")]
        [TestCase("kind:bytes", "kind:lines", "kind:bytes,lines")]
        [TestCase("kind:bytes,lines", "kind:LINES", "kind:bytes,lines")]
        [TestCase("kind:bytes", "-kind:lines", "kind:bytes -kind:lines")]
        [TestCase("kind:bytes -kind:lines", "-kind:notes", "kind:bytes -kind:lines,notes")]
        [TestCase("kind:bytes,lines dir:in", "-kind:lines", "kind:bytes dir:in -kind:lines")]
        [TestCase("kind:bytes dir:in", "-kind:bytes", "dir:in -kind:bytes")]
        [TestCase("-kind:bytes dir:in", "kind:bytes", "dir:in kind:bytes")]
        [TestCase("  kind:bytes    dir:in ", "device:8", "kind:bytes dir:in device:8")]
        [TestCase("text:\"READ ERROR\" kind:bytes", "kind:lines", "text:\"READ ERROR\" kind:bytes,lines")]
        [TestCase("text:\"a, b\"", "text:\"c d\"", "text:\"a, b\",\"c d\"")]
        [TestCase("error", "error", "error")]
        [TestCase("kind:bytes", "  ", "kind:bytes")]
        public void Add_JoinsTheTermToTheFilter(string? text, string term, string expected)
        {
            Assert.That(BusFilterEdit.Add(text, term), Is.EqualTo(expected));
        }

        /// <summary>
        /// The terms of an event are one for each field that says something about it; a field with no value for
        /// the event, and a word that stands for two other fields, give none.
        /// </summary>
        [Test]
        public void TermsOf_GivesOneTermForEachFieldThatSaysSomething()
        {
            Bus bus = new Bus();
            List<string> terms = new List<string>();

            BusFilterEdit.TermsOf(bus, new BusTraceRecord(1, 0, 0x3F8, 0x41, BusActivityKind.IoWrite, 2), terms);
            Assert.That(terms, Is.EqualTo(new[] { "kind:out", "port:3F8", "card:2" }));

            terms.Clear();
            BusFilterEdit.TermsOf(bus, new BusTraceRecord(2, 0, 5, 1, BusActivityKind.Control, 3), terms);
            Assert.That(terms, Is.EqualTo(new[] { "kind:irq", "card:3" }), "an interrupt has no port");
        }

        // kind (in, out, irq), port (hex; none for an interrupt), card (decimal), and a word for port or card.
        private sealed class Bus : IBusFilterFields
        {
            private readonly BusFilterField[] _fields;

            public Bus()
            {
                BusFilterField port = BusFilterField.OfHex("port", "the port", 0, 0xFFFF);
                _fields = new[]
                {
                    BusFilterField.OfNames("kind", "what happened", new[]
                    {
                        new BusFilterValue("in", 1L << 0, "a port is read"),
                        new BusFilterValue("out", 1L << 1, "a port is written"),
                        new BusFilterValue("irq", 1L << 2, "an interrupt line changes"),
                    }),
                    port,
                    BusFilterField.OfDecimal("card", "the card", 0, 15),
                    BusFilterField.OfEither("either", "the port or the card", port, 1, 2),
                };
            }

            public IReadOnlyList<BusFilterField> FilterFields => _fields;

            public long FilterFieldValue(in BusTraceRecord record, int field)
            {
                bool irq = record.Kind == BusActivityKind.Control;
                switch (field)
                {
                    case 0: return irq ? 2 : record.Kind == BusActivityKind.IoRead ? 0 : 1;
                    case 1: return irq ? BusRecordFilter.NoValue : record.Address;
                    case 2: return record.Member;
                    default: return BusRecordFilter.NoValue;
                }
            }
        }
    }
}
