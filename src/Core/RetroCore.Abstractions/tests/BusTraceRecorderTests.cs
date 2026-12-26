//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The bus trace store (<see cref="BusTraceRecorder"/>) and the shared filter text reader
    /// (<see cref="BusTraceFilterText"/>).
    /// </summary>
    [TestFixture]
    public class BusTraceRecorderTests
    {
        /// <summary>
        /// A new store keeps the first records once full, refuses the rest and counts them.
        /// </summary>
        [Test]
        public void KeepFirst_IsTheDefault_AndRefusesWhatDoesNotFit()
        {
            BusTraceRecorder r = new BusTraceRecorder(3);
            Assert.That(r.Mode, Is.EqualTo(BusTraceFullMode.KeepFirst));

            for (uint i = 1; i <= 5; i++)
            {
                r.Add(i * 10, 0x300 + i, i, BusActivityKind.IoWrite, 2);
            }

            Assert.That(r.Count, Is.EqualTo(3));
            Assert.That(r.Lost, Is.EqualTo(2));
            Assert.That(r.Offered, Is.EqualTo(5));
            Assert.That(r.Get(0).Value, Is.EqualTo(1u));
            Assert.That(r.Get(2).Value, Is.EqualTo(3u));
            Assert.That(r.Get(2).Number, Is.EqualTo(3L));
            Assert.That(r.Get(1).Time, Is.EqualTo(20UL));
            Assert.That(r.Get(1).Address, Is.EqualTo(0x302u));
            Assert.That(r.Get(1).Member, Is.EqualTo(2));
            Assert.That(r.Get(1).Kind, Is.EqualTo(BusActivityKind.IoWrite));
        }

        /// <summary>
        /// Keeping the newest, the oldest records go, the lost count says how many, and the
        /// records keep their numbers so the gap shows.
        /// </summary>
        [Test]
        public void KeepNewest_OverwritesTheOldest_AndKeepsTheNumbers()
        {
            BusTraceRecorder r = new BusTraceRecorder(3) { Mode = BusTraceFullMode.KeepNewest };

            for (uint i = 1; i <= 7; i++)
            {
                r.Add(0, 0, i, BusActivityKind.IoRead, 0);
            }

            Assert.That(r.Count, Is.EqualTo(3));
            Assert.That(r.Lost, Is.EqualTo(4));
            Assert.That(new[] { r.Get(0).Value, r.Get(1).Value, r.Get(2).Value }, Is.EqualTo(new uint[] { 5, 6, 7 }));
            Assert.That(new[] { r.Get(0).Number, r.Get(1).Number, r.Get(2).Number }, Is.EqualTo(new long[] { 5, 6, 7 }));
        }

        /// <summary>
        /// Clearing forgets the records and both counters; resizing does too, and the new size
        /// holds.
        /// </summary>
        [Test]
        public void ClearAndResize_StartAgain()
        {
            BusTraceRecorder r = new BusTraceRecorder(2);
            r.Add(0, 0, 1, BusActivityKind.Dma, 0);
            r.Add(0, 0, 2, BusActivityKind.Dma, 0);
            r.Add(0, 0, 3, BusActivityKind.Dma, 0);

            r.Clear();
            Assert.That(r.Count, Is.EqualTo(0));
            Assert.That(r.Lost, Is.EqualTo(0));
            r.Add(0, 0, 9, BusActivityKind.Dma, 0);
            Assert.That(r.Get(0).Number, Is.EqualTo(1L), "numbers start again after a clear");

            r.Resize(4);
            Assert.That(r.Capacity, Is.EqualTo(4));
            Assert.That(r.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// Asking for a record that is not kept, or a size out of range, throws.
        /// </summary>
        [Test]
        public void OutOfRange_Throws()
        {
            BusTraceRecorder r = new BusTraceRecorder(2);
            r.Add(0, 0, 1, BusActivityKind.Dma, 0);

            Assert.Throws<ArgumentOutOfRangeException>(() => r.Get(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.Resize(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BusTraceRecorder(BusTraceRecorder.MaxCapacity + 1));
        }

        /// <summary>
        /// Filter text splits into terms on spaces and into values on commas, keys in lower case.
        /// </summary>
        [Test]
        public void FilterText_SplitsIntoTermsAndValues()
        {
            List<BusTraceFilterTerm> terms = new List<BusTraceFilterTerm>();

            Assert.That(BusTraceFilterText.TryParse("  Card:2  port:3F8-3FF,2F8 ", terms, out string error), Is.True, error);

            Assert.That(terms.Count, Is.EqualTo(2));
            Assert.That(terms[0].Key, Is.EqualTo("card"));
            Assert.That(terms[0].Values, Is.EqualTo(new[] { "2" }));
            Assert.That(terms[1].Key, Is.EqualTo("port"));
            Assert.That(terms[1].Values, Is.EqualTo(new[] { "3F8-3FF", "2F8" }));
            Assert.That(BusTraceFilterText.TryParse("", terms, out error), Is.True);
            Assert.That(terms, Is.Empty);
        }

        /// <summary>
        /// A word without a key and a value is refused, and nothing is kept.
        /// </summary>
        /// <param name="text">
        /// The refused text.
        /// </param>
        [TestCase("card")]
        [TestCase(":2")]
        [TestCase("card:")]
        [TestCase("card:2 port:,")]
        public void FilterText_RefusesAWordThatIsNotATerm(string text)
        {
            List<BusTraceFilterTerm> terms = new List<BusTraceFilterTerm>();

            Assert.That(BusTraceFilterText.TryParse(text, terms, out string error), Is.False);
            Assert.That(error, Is.Not.Empty);
            Assert.That(terms, Is.Empty);
        }

        /// <summary>
        /// Port numbers read as hex, with or without 0x or h, alone or as a range.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <param name="first">
        /// The first number.
        /// </param>
        /// <param name="last">
        /// The last number.
        /// </param>
        [TestCase("3F8", 0x3F8u, 0x3F8u)]
        [TestCase("0x3f8", 0x3F8u, 0x3F8u)]
        [TestCase("3F8h", 0x3F8u, 0x3F8u)]
        [TestCase("3F8-3FF", 0x3F8u, 0x3FFu)]
        [TestCase("0x2F8-2FFh", 0x2F8u, 0x2FFu)]
        public void HexRange_ReadsTheWaysPortsAreWritten(string text, uint first, uint last)
        {
            Assert.That(BusTraceFilterText.TryParseHexRange(text, out uint a, out uint b), Is.True);
            Assert.That(a, Is.EqualTo(first));
            Assert.That(b, Is.EqualTo(last));
        }

        /// <summary>
        /// A range backwards, or text that is not hex, is refused.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        [TestCase("3FF-3F8")]
        [TestCase("COM1")]
        [TestCase("")]
        [TestCase("-3F8")]
        public void HexRange_RefusesWhatIsNotARange(string text)
        {
            Assert.That(BusTraceFilterText.TryParseHexRange(text, out uint _, out uint _), Is.False);
        }

        /// <summary>
        /// Two recorders on one order counter take their numbers from it in the order the events
        /// came, so the numbers interleave; a clear does not take the counter back, and a lost
        /// event still takes a number.
        /// </summary>
        [Test]
        public void SharedOrder_NumbersEventsAcrossRecorders()
        {
            BusTraceOrder order = new BusTraceOrder();
            BusTraceRecorder a = new BusTraceRecorder(2) { Order = order };
            BusTraceRecorder b = new BusTraceRecorder(4) { Order = order };

            a.Add(0, 1, 0, BusActivityKind.Write, 0);
            b.Add(0, 2, 0, BusActivityKind.Write, 0);
            a.Add(0, 3, 0, BusActivityKind.Write, 0);
            a.Add(0, 4, 0, BusActivityKind.Write, 0);   // a is full and keeps the first: lost, number 4
            b.Add(0, 5, 0, BusActivityKind.Write, 0);

            Assert.That(new[] { a.Get(0).Number, a.Get(1).Number }, Is.EqualTo(new long[] { 1, 3 }));
            Assert.That(new[] { b.Get(0).Number, b.Get(1).Number }, Is.EqualTo(new long[] { 2, 5 }));
            Assert.That(a.Lost, Is.EqualTo(1L));

            b.Clear();
            b.Add(0, 6, 0, BusActivityKind.Write, 0);
            Assert.That(b.Get(0).Number, Is.EqualTo(6L), "a clear does not take the machine's counter back");
            Assert.That(order.Last, Is.EqualTo(6L));
        }

        /// <summary>
        /// A marker is kept with the number it was given, reads back its text, and is forgotten
        /// by a clear like any record.
        /// </summary>
        [Test]
        public void Marker_KeepsItsNumberAndText()
        {
            BusTraceRecorder r = new BusTraceRecorder(4);
            r.Add(0, 1, 0, BusActivityKind.Write, 0);
            r.AddMarker(42, 7, "step two");

            BusTraceRecord marker = r.Get(1);
            Assert.That(marker.IsMarker, Is.True);
            Assert.That(r.Get(0).IsMarker, Is.False);
            Assert.That(marker.Number, Is.EqualTo(42L));
            Assert.That(marker.Time, Is.EqualTo(7UL));
            Assert.That(r.MarkerText(in marker), Is.EqualTo("step two"));

            r.Clear();
            Assert.That(r.Count, Is.EqualTo(0));
        }
    }
}
