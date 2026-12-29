//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using NUnit.Framework;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Readers.SourceMap;

namespace RetroCore.Debugger.Symbols.Tests.Readers
{
    /// <summary>
    /// The source maps of the Norsk Data linkers.
    /// </summary>
    [TestFixture]
    public sealed class ProgramSymbolBuilderTests
    {
        // One entry of each kind that the linkers nd100-ld, aout2brf and ndlink write.
        private const string Map =
            "# x.c:7 -> 000100\r\n; x.c:8 -> 000110\r\n\r\nFUNC:add -> 000054\r\nPARAM:add:a:int -> 2\r\nLOCAL:sum:int -> -1\r\n"
            + "LBRAC:add -> 000060\r\nCODE:000063 -> 170577\r\nCODE:000063 -> 170577 004000\r\nx.c:4 -> 000063\r\nx.c:5 -> 0x0800000A\r\n"
            + "GLOBAL:total:4 bytes(0:3) -> 000146\r\nx.c:6 -> 99\r\n";

        private static ProgramSymbols Read(bool withLines, bool withVariables)
        {
            ProgramSymbolBuilder builder = new ProgramSymbolBuilder("p.out");
            builder.AddSourceMap(Map, withLines, withVariables);
            return builder.Build("test")!;
        }

        /// <summary>
        /// Lines, functions and variables are taken; octal and hexadecimal addresses; no source file named CODE.
        /// </summary>
        [Test]
        public void EveryKindOfEntry()
        {
            ProgramSymbols symbols = Read(withLines: true, withVariables: true);
            Assert.That(symbols.TryResolveName("add", out SymbolEntry add), Is.True);
            Assert.That(add.Address, Is.EqualTo(44u));
            Assert.That(symbols.TryResolveName("total", out SymbolEntry total), Is.True);
            Assert.That(total.Address, Is.EqualTo(102u));
            Assert.That(total.Kind, Is.EqualTo(SymbolKind.GlobalVariable));
            Assert.That(symbols.FindAddress("x.c", 4).Address, Is.EqualTo(51u));
            Assert.That(symbols.FindAddress("x.c", 5).Address, Is.EqualTo(0x0800000Au));
            Assert.That(symbols.EnumerateSourceFiles(), Has.Count.EqualTo(1));
            Assert.That(symbols.GetExecutableLines("x.c", 1, 100), Has.Count.EqualTo(2), "99 is no octal address");
        }

        /// <summary>
        /// Lines and variables can be left out.
        /// </summary>
        [Test]
        public void LinesAndVariables_CanBeLeftOut()
        {
            ProgramSymbols symbols = Read(withLines: false, withVariables: false);
            Assert.That(symbols.TryResolveName("add", out _), Is.True);
            Assert.That(symbols.TryResolveName("total", out _), Is.False);
            Assert.That(symbols.EnumerateSourceFiles(), Is.Empty);
        }

        /// <summary>
        /// A map with nothing to use gives no table.
        /// </summary>
        [Test]
        public void NothingToRead_GivesNothing()
        {
            ProgramSymbolBuilder builder = new ProgramSymbolBuilder("p.out");
            builder.AddSourceMap("# only this\n -> \nCODE:1 -> 2\n", true, true);
            Assert.That(builder.Build("test"), Is.Null);
        }
    }
}
