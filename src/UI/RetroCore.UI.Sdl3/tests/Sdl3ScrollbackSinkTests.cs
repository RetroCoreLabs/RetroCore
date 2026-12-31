//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.UI.TextOverlay;
using NUnit.Framework;

namespace RetroCore.UI.Sdl3.Tests
{
    [TestFixture]
    public sealed class Sdl3ScrollbackSinkTests
    {
        [Test]
        public void Ctor_Null_Buffer_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new Sdl3ScrollbackSink(null!));
        }

        [Test]
        public void WriteLine_Appends_CommandOutput_Line()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(16);
            Sdl3ScrollbackSink sink = new Sdl3ScrollbackSink(buf);

            sink.WriteLine("pong");

            Assert.That(buf.Count, Is.EqualTo(1));
            Assert.That(buf[0].Text, Is.EqualTo("pong"));
            Assert.That(buf[0].Kind, Is.EqualTo(ScrollbackLineKind.CommandOutput));
        }

        [Test]
        public void WriteError_Tags_Line_As_CommandError()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(16);
            Sdl3ScrollbackSink sink = new Sdl3ScrollbackSink(buf);

            sink.WriteError("boom");

            Assert.That(buf[0].Kind, Is.EqualTo(ScrollbackLineKind.CommandError));
        }

        [Test]
        public void WriteText_Splits_On_Newlines()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(16);
            Sdl3ScrollbackSink sink = new Sdl3ScrollbackSink(buf);

            sink.WriteText("line 1\r\nline 2\nline 3");

            Assert.That(buf.Count, Is.EqualTo(3));
            Assert.That(buf[0].Text, Is.EqualTo("line 1"));
            Assert.That(buf[1].Text, Is.EqualTo("line 2"));
            Assert.That(buf[2].Text, Is.EqualTo("line 3"));
        }

        [Test]
        public void WriteTable_Produces_Header_Underline_And_Rows()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(16);
            Sdl3ScrollbackSink sink = new Sdl3ScrollbackSink(buf);
            TableModel table = new TableModel("Id", "Name");
            table.AddRow("1", "alpha");
            table.AddRow("2", "beta");

            sink.WriteTable(table);

            // header, underline, 2 rows = 4 lines
            Assert.That(buf.Count, Is.EqualTo(4));
            Assert.That(buf[0].Text, Does.Contain("Id").And.Contains("Name"));
            // underline uses dashes that match column-name widths
            Assert.That(buf[1].Text, Does.Match("-+\\s+-+"));
            Assert.That(buf[2].Text, Does.Contain("1").And.Contains("alpha"));
            Assert.That(buf[3].Text, Does.Contain("2").And.Contains("beta"));
        }

        [Test]
        public void WriteTree_Indents_Per_Depth()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(16);
            Sdl3ScrollbackSink sink = new Sdl3ScrollbackSink(buf);

            // root → child → grandchild
            TreeNode root = new TreeNode("root");
            TreeNode child = root.AddChild("child");
            child.AddChild("grandchild");
            TreeModel tree = new TreeModel(root);

            sink.WriteTree(tree);

            Assert.That(buf[0].Text, Is.EqualTo("root"));
            Assert.That(buf[1].Text, Is.EqualTo("  child"));
            Assert.That(buf[2].Text, Is.EqualTo("    grandchild"));
        }

        [Test]
        public void AppendUserEcho_Uses_UserEcho_Kind()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(16);
            Sdl3ScrollbackSink sink = new Sdl3ScrollbackSink(buf);

            sink.AppendUserEcho("cli> help");

            Assert.That(buf[0].Kind, Is.EqualTo(ScrollbackLineKind.UserEcho));
            Assert.That(buf[0].Text, Is.EqualTo("cli> help"));
        }

        [Test]
        public void WriteProgress_Formats_Indeterminate_And_Percentage()
        {
            ScrollbackBuffer buf = new ScrollbackBuffer(16);
            Sdl3ScrollbackSink sink = new Sdl3ScrollbackSink(buf);

            sink.WriteProgress(ProgressModel.Indeterminate("indet"));
            sink.WriteProgress(new ProgressModel("step 2", 0.42));

            Assert.That(buf[0].Text, Does.Contain("indet").And.Contain("…"));
            Assert.That(buf[1].Text, Does.Contain("step 2").And.Contain("42%"));
        }
    }
}
