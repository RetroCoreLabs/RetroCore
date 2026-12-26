//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.UI.TextOverlay.Tests
{
    [TestFixture]
    public sealed class ScrollbackBufferTests
    {
        [Test]
        public void Ctor_Rejects_Non_Positive_Capacity()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ScrollbackBuffer(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ScrollbackBuffer(-1));
        }

        [Test]
        public void Empty_Buffer_Reports_Zero_Count()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(8);

            Assert.That(buf.Count, Is.EqualTo(0));
            Assert.That(buf.Capacity, Is.EqualTo(8));
            Assert.Throws<ArgumentOutOfRangeException>(() => { _ = buf[0]; });
        }

        [Test]
        public void Append_Below_Capacity_Retains_All_Lines_In_Order()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(4);

            buf.Append("a", ScrollbackLineKind.CommandOutput);
            buf.Append("b", ScrollbackLineKind.CommandOutput);
            buf.Append("c", ScrollbackLineKind.CommandOutput);

            Assert.That(buf.Count, Is.EqualTo(3));
            Assert.That(buf[0].Text, Is.EqualTo("a"));
            Assert.That(buf[1].Text, Is.EqualTo("b"));
            Assert.That(buf[2].Text, Is.EqualTo("c"));
        }

        [Test]
        public void Append_Above_Capacity_Drops_Oldest()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(3);

            buf.Append("a", ScrollbackLineKind.CommandOutput);
            buf.Append("b", ScrollbackLineKind.CommandOutput);
            buf.Append("c", ScrollbackLineKind.CommandOutput);
            buf.Append("d", ScrollbackLineKind.CommandOutput);   // evicts "a"
            buf.Append("e", ScrollbackLineKind.CommandOutput);   // evicts "b"

            Assert.That(buf.Count, Is.EqualTo(3));
            Assert.That(buf[0].Text, Is.EqualTo("c"));
            Assert.That(buf[1].Text, Is.EqualTo("d"));
            Assert.That(buf[2].Text, Is.EqualTo("e"));
        }

        [Test]
        public void Append_Preserves_Line_Kind()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(4);
            buf.Append("cmd", ScrollbackLineKind.UserEcho);
            buf.Append("result", ScrollbackLineKind.CommandOutput);
            buf.Append("oops", ScrollbackLineKind.CommandError);
            buf.Append("trace", ScrollbackLineKind.Trace);

            Assert.That(buf[0].Kind, Is.EqualTo(ScrollbackLineKind.UserEcho));
            Assert.That(buf[1].Kind, Is.EqualTo(ScrollbackLineKind.CommandOutput));
            Assert.That(buf[2].Kind, Is.EqualTo(ScrollbackLineKind.CommandError));
            Assert.That(buf[3].Kind, Is.EqualTo(ScrollbackLineKind.Trace));
        }

        [Test]
        public void CopyTail_Returns_Newest_Entries_In_Oldest_First_Order()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(10);
            for (int i = 0; i < 5; i++) buf.Append(i.ToString(), ScrollbackLineKind.CommandOutput);

            ScrollbackLine[] dst = new ScrollbackLine[3];
            int copied = buf.CopyTail(3, dst, 0);

            Assert.That(copied, Is.EqualTo(3));
            Assert.That(dst[0].Text, Is.EqualTo("2"));
            Assert.That(dst[1].Text, Is.EqualTo("3"));
            Assert.That(dst[2].Text, Is.EqualTo("4"));
        }

        [Test]
        public void CopyTail_Clamps_To_Actual_Count()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(10);
            buf.Append("only", ScrollbackLineKind.CommandOutput);

            ScrollbackLine[] dst = new ScrollbackLine[5];
            int copied = buf.CopyTail(5, dst, 0);

            Assert.That(copied, Is.EqualTo(1));
            Assert.That(dst[0].Text, Is.EqualTo("only"));
        }

        [Test]
        public void CopyTail_Honors_Destination_Offset()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(10);
            buf.Append("x", ScrollbackLineKind.CommandOutput);
            buf.Append("y", ScrollbackLineKind.CommandOutput);

            ScrollbackLine[] dst = new ScrollbackLine[5];
            dst[0] = new ScrollbackLine("untouched", ScrollbackLineKind.Trace);
            int copied = buf.CopyTail(2, dst, 2);

            Assert.That(copied, Is.EqualTo(2));
            Assert.That(dst[0].Text, Is.EqualTo("untouched"), "offset 0 slot must not be overwritten");
            Assert.That(dst[2].Text, Is.EqualTo("x"));
            Assert.That(dst[3].Text, Is.EqualTo("y"));
        }

        [Test]
        public void Clear_Resets_Count_Without_Growing_Capacity()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(4);
            buf.Append("a", ScrollbackLineKind.CommandOutput);
            buf.Append("b", ScrollbackLineKind.CommandOutput);

            buf.Clear();

            Assert.That(buf.Count, Is.EqualTo(0));
            Assert.That(buf.Capacity, Is.EqualTo(4));
            Assert.Throws<ArgumentOutOfRangeException>(() => { _ = buf[0]; });
        }

        [Test]
        public void Append_After_Clear_Starts_Fresh()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(3);
            buf.Append("old", ScrollbackLineKind.CommandOutput);
            buf.Clear();
            buf.Append("new", ScrollbackLineKind.CommandOutput);

            Assert.That(buf.Count, Is.EqualTo(1));
            Assert.That(buf[0].Text, Is.EqualTo("new"));
        }

        /// <summary>
        /// Two writer threads, a reader copying the tail and a thread clearing, all at once: no
        /// line is lost or torn and no read goes out of range.
        /// </summary>
        /// <remarks>
        /// retrocore-cli runs its machine on the engine thread since 2026-12-09, so machine
        /// messages, MCP command output and typed commands reach this buffer from different
        /// threads while the window draws it. Without the lock the writers lose lines (two writes
        /// take the same slot) and a copy made during a clear reads past the count.
        /// </remarks>
        [Test]
        public void Concurrent_Writers_Readers_And_Clear_Stay_Consistent()
        {
            const int PerWriter = 200_000;
            ScrollbackBuffer counted = new ScrollbackBuffer(1_000_000);
            ScrollbackBuffer churned = new ScrollbackBuffer(64);
            Exception? failure = null;
            ScrollbackLine[] copy = new ScrollbackLine[64];
            bool writersDone = false;

            System.Threading.Thread writerA = new System.Threading.Thread(() =>
            {
                for (int i = 0; i < PerWriter; i++)
                {
                    counted.Append("a", ScrollbackLineKind.CommandOutput);
                    churned.Append("a", ScrollbackLineKind.CommandOutput);
                }
            });
            System.Threading.Thread writerB = new System.Threading.Thread(() =>
            {
                for (int i = 0; i < PerWriter; i++)
                {
                    counted.Append("b", ScrollbackLineKind.CommandOutput);
                    churned.Append("b", ScrollbackLineKind.CommandOutput);
                }
            });
            System.Threading.Thread reader = new System.Threading.Thread(() =>
            {
                try
                {
                    while (!System.Threading.Volatile.Read(ref writersDone))
                    {
                        int got = churned.CopyTail(64, copy, 0);
                        for (int i = 0; i < got; i++)
                        {
                            if (copy[i].Text != "a" && copy[i].Text != "b")
                            {
                                throw new InvalidOperationException("Torn line: '" + copy[i].Text + "'.");
                            }
                        }

                        churned.Clear();
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });

            writerA.Start();
            writerB.Start();
            reader.Start();
            writerA.Join();
            writerB.Join();
            System.Threading.Volatile.Write(ref writersDone, true);
            reader.Join();

            Assert.That(failure, Is.Null, failure?.ToString());
            Assert.That(counted.Count, Is.EqualTo(2 * PerWriter));
        }

        /// <summary>
        /// A reader gets only the lines appended since it last looked, also after the oldest fell off
        /// the back and after a Clear.
        /// </summary>
        [Test]
        public void CopySince_GivesOnlyTheNewLines()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(3);
            ScrollbackLine[] got = new ScrollbackLine[10];
            buf.Append("a", ScrollbackLineKind.CommandOutput);
            buf.Append("b", ScrollbackLineKind.CommandOutput);
            Assert.That(buf.CopySince(0, got, out long seen), Is.EqualTo(2));
            Assert.That(got[1].Text, Is.EqualTo("b"));
            Assert.That(buf.CopySince(seen, got, out seen), Is.EqualTo(0));

            // Five more into a buffer of three: the three still held come back.
            for (int i = 0; i < 5; i++) buf.Append("n" + i, ScrollbackLineKind.CommandOutput);
            Assert.That(buf.CopySince(seen, got, out seen), Is.EqualTo(3));
            Assert.That(got[0].Text, Is.EqualTo("n2"));
            Assert.That(got[2].Text, Is.EqualTo("n4"));

            // Clear does not reset the count: the line after it is the only new one.
            buf.Clear();
            buf.Append("z", ScrollbackLineKind.CommandOutput);
            Assert.That(buf.CopySince(seen, got, out seen), Is.EqualTo(1));
            Assert.That(got[0].Text, Is.EqualTo("z"));
            Assert.That(seen, Is.EqualTo(8));
        }

        [Test]
        public void ReplaceFromEnd_changes_a_line_in_place_also_after_the_ring_wrapped()
        {
            ScrollbackBuffer b = new ScrollbackBuffer(3);
            b.Append("a", ScrollbackLineKind.CommandOutput);
            b.Append("b", ScrollbackLineKind.CommandOutput);
            b.Append("c", ScrollbackLineKind.CommandOutput);
            b.Append("d", ScrollbackLineKind.CommandOutput);   // the ring has wrapped: b, c, d

            Assert.That(b.ReplaceFromEnd(0, new ScrollbackLine("D", ScrollbackLineKind.CommandOutput)), Is.True);
            Assert.That(b.ReplaceFromEnd(2, new ScrollbackLine("B", ScrollbackLineKind.CommandOutput)), Is.True);
            Assert.That(b.ReplaceFromEnd(3, new ScrollbackLine("x", ScrollbackLineKind.CommandOutput)), Is.False);

            Assert.That(b[0].Text, Is.EqualTo("B"));
            Assert.That(b[1].Text, Is.EqualTo("c"));
            Assert.That(b[2].Text, Is.EqualTo("D"));
            Assert.That(b.TotalAppended, Is.EqualTo(4));
        }
    }
}
