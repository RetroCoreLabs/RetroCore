//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System.IO;
using NUnit.Framework;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Readers.Cc65;
using RetroCore.Debugger.Symbols.Readers.SourceMap;

namespace RetroCore.Debugger.Symbols.Tests.Readers
{
    /// <summary>
    /// The debug files of ld65. The two programs in Fixtures/Cc65 were made with cc65 2.19:
    ///  - <c>border</c>: <c>ca65 -g -t c64</c>, <c>ld65 -C c64-asm.cfg --dbgfile</c>.
    ///  - <c>count</c>: <c>cl65 -g -t c64 -Wl --dbgfile</c> from a C file and an assembler file with a macro.
    /// </summary>
    [TestFixture]
    public sealed class Cc65DebugFileTests
    {
        private static readonly string Folder = Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Cc65");

        private static ProgramSymbols Read(string program) => Cc65DebugFile.ReadBeside(Path.Combine(Folder, program))!;

        /// <summary>
        /// Each instruction of the assembler program has its line, found from the line and from the address.
        /// </summary>
        /// <param name="line">The line in border.s.</param>
        /// <param name="address">Where its code is, read from the program file.</param>
        [TestCase(7, 0x080Du)]  // start:  lda #COLOR_BLACK
        [TestCase(8, 0x080Fu)]
        [TestCase(11, 0x0814u)] // loop:   jsr next_colour
        [TestCase(17, 0x081Du)] //         stx VIC_BORDER
        [TestCase(22, 0x0827u)] // done:   rts
        [TestCase(28, 0x082Fu)] //         rts, the last one
        public void Assembler_LineAndAddress(int line, uint address)
        {
            ProgramSymbols symbols = Read("border.prg");
            string source = Path.Combine(Folder, "border.s");
            AddressLookupResult found = symbols.FindAddress(source, line);
            Assert.That(found.MatchKind, Is.EqualTo(SymbolMatchKind.Exact));
            Assert.That(found.Address, Is.EqualTo(address));
            Assert.That(symbols.TryGetSourceLocation(address, out SourceLocation at), Is.True);
            Assert.That(at.Line, Is.EqualTo(line));
            Assert.That(at.Path, Is.EqualTo(source), "the whole path, so that an editor can open it");
        }

        /// <summary>
        /// A line without code, such as a comment, gives the next line that has some; a file with only names has none.
        /// </summary>
        [Test]
        public void Assembler_CommentLine_AndNamesFile()
        {
            ProgramSymbols symbols = Read("border.prg");
            AddressLookupResult found = symbols.FindAddress("border.s", 15);
            Assert.That(found.ResolvedLine, Is.EqualTo(17));
            Assert.That(symbols.FindAddress("vic.inc", 2).MatchKind, Is.EqualTo(SymbolMatchKind.None));
        }

        /// <summary>
        /// Outside the program there is no line and no name: the C64 often stands in its ROM.
        /// </summary>
        /// <param name="address">An address before, just after and far after the program.</param>
        [TestCase(0x0400u)]
        [TestCase(0x0830u)]
        [TestCase(0xE5CDu)]
        public void OutsideTheProgram_NoLineAndNoName(uint address)
        {
            ProgramSymbols symbols = Read("border.prg");
            Assert.That(symbols.TryGetSourceLocation(address, out _), Is.False);
            Assert.That(symbols.TryResolveAddress(address, out _), Is.False);
            Assert.That(symbols.TryResolveAddressName(address, out _, out _), Is.False);
        }

        /// <summary>
        /// Labels name the code after them, hardware addresses only themselves; small numbers are no addresses.
        /// </summary>
        [Test]
        public void Names()
        {
            ProgramSymbols symbols = Read("border.prg");
            Assert.That(symbols.TryResolveAddress(0x0829, out SymbolEntry wait), Is.True);
            Assert.That(wait.Name, Is.EqualTo("wait"));
            Assert.That(symbols.TryResolveExactAddress(0xD020, out SymbolEntry border), Is.True);
            Assert.That(border.Name, Is.EqualTo("VIC_BORDER"));
            Assert.That(symbols.TryResolveAddress(0xD022, out _), Is.False);
            Assert.That(symbols.TryResolveName("COLOR_BLACK", out _), Is.False);
            Assert.That(symbols.TryResolveName("next_colour", out _), Is.True);
        }

        /// <summary>
        /// In a C program each address of a statement has the line of the C file, and names are those of the C source.
        /// </summary>
        [Test]
        public void C_LinesAndNames()
        {
            ProgramSymbols symbols = Read("count.prg");
            Assert.That(symbols.TryResolveName("add", out SymbolEntry add), Is.True);
            Assert.That(add.Kind, Is.EqualTo(SymbolKind.Function));
            Assert.That(symbols.TryResolveName("total", out SymbolEntry total), Is.True);
            Assert.That(total.Kind, Is.EqualTo(SymbolKind.GlobalVariable));
            Assert.That(symbols.TryResolveName("main", out SymbolEntry main), Is.True);

            for (uint address = add.Address; address < main.Address; address++)
            {
                Assert.That(symbols.TryGetSourceLocation(address, out SourceLocation at), Is.True);
                Assert.That(Path.GetFileName(at.Path), Is.EqualTo("count.c"), address.ToString("X4"));
                Assert.That(at.Line, Is.InRange(5, 7), address.ToString("X4"));
                Assert.That(symbols.TryResolveAddress(address, out SymbolEntry near), Is.True);
                Assert.That(near.Name, Is.EqualTo("add"), "a label of the compiler is not shown");
            }
            Assert.That(symbols.FindAddress("count.c", 13).Address, Is.GreaterThan(main.Address));
        }

        /// <summary>
        /// Code from a macro belongs to the line that uses the macro.
        /// </summary>
        [Test]
        public void Macro_GivesTheLineThatUsesIt()
        {
            ProgramSymbols symbols = Read("count.prg");
            AddressLookupResult first = symbols.FindAddress("mac.s", 8);
            AddressLookupResult second = symbols.FindAddress("mac.s", 9);
            Assert.That(first.MatchKind, Is.EqualTo(SymbolMatchKind.Exact));
            Assert.That(second.Address - first.Address, Is.EqualTo(5u), "lda # and sta absolute");
            Assert.That(symbols.TryGetSourceLocation(first.Address, out SourceLocation at), Is.True);
            Assert.That(at.Line, Is.EqualTo(8));
            Assert.That(symbols.TryGetSourceLocation(first.Address + 2, out at), Is.True);
            Assert.That(at.Line, Is.EqualTo(8), "the second instruction of the macro");
        }

        /// <summary>
        /// The lines of the cc65 library are left out, which newer versions of cc65 write as well; a file that the
        /// program and the library both use stays.
        /// </summary>
        [Test]
        public void LibraryLines_AreLeftOut()
        {
            const string Text = "version\tmajor=2,minor=0\n"
                + "file\tid=0,name=\"game.c\",size=1,mtime=0x0,mod=0\nfile\tid=1,name=\"cbm/cputc.s\",size=1,mtime=0x0,mod=1\nfile\tid=2,name=\"both.inc\",size=1,mtime=0x0,mod=1+0\n"
                + "line\tid=0,file=0,line=4,type=1,span=0\nline\tid=1,file=1,line=9,span=1\nline\tid=2,file=2,line=3,span=2\n"
                + "mod\tid=0,name=\"game.o\",file=0\nmod\tid=1,name=\"cputc.o\",file=1,lib=0\n"
                + "seg\tid=0,name=\"CODE\",start=0x001000,size=0x0009,addrsize=absolute,type=ro\n"
                + "span\tid=0,seg=0,start=0,size=3\nspan\tid=1,seg=0,start=3,size=3\nspan\tid=2,seg=0,start=6,size=3\n";
            ProgramSymbols symbols = Cc65DebugFile.Read(Text, "game.prg")!;
            Assert.That(symbols.TryGetSourceLocation(0x1002, out SourceLocation at), Is.True);
            Assert.That(at.Line, Is.EqualTo(4));
            Assert.That(symbols.TryGetSourceLocation(0x1003, out _), Is.False, "in the library");
            Assert.That(symbols.TryGetSourceLocation(0x1006, out at), Is.True);
            Assert.That(at.Line, Is.EqualTo(3));
        }

        /// <summary>
        /// A program built into a folder below its source still finds the source.
        /// </summary>
        [Test]
        public void SourceInAFolderAbove()
        {
            string text = File.ReadAllText(Path.Combine(Folder, "border.dbg"));
            ProgramSymbols symbols = Cc65DebugFile.Read(text, Path.Combine(Folder, "build", "border.prg"))!;
            Assert.That(symbols.TryGetSourceLocation(0x080D, out SourceLocation at), Is.True);
            Assert.That(at.Path, Is.EqualTo(Path.Combine(Folder, "border.s")));
        }

        /// <summary>
        /// Another program's .dbg file is not read, and a program without one has no symbols.
        /// </summary>
        [Test]
        public void NotFromLd65()
        {
            Assert.That(Cc65DebugFile.Read("Microsoft C/C++ program database", "p.prg"), Is.Null);
            Assert.That(Cc65DebugFile.Read("version\tmajor=2,minor=0\n", "p.prg"), Is.Null);
            Assert.That(Cc65DebugFile.ReadBeside(Path.Combine(Folder, "none.prg")), Is.Null);
        }
    }
}
