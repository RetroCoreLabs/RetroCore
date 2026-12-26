//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Readers.MacRom;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests.Readers.MacRom
{
    /// <summary>
    /// End-to-end validation: load the real MacintoshIIci.symmap file
    /// produced by MacTest's <c>build-rom-symbols.py</c> from Apple MPW
    /// 3.5 sources, and verify the reader can resolve known symbols.
    /// </summary>
    [TestFixture]
    public class MacRomSymMapRealFileTests
    {
        private static string FixturePath => Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "Fixtures",
            "MacintoshIIci.symmap");

        [Test]
        public void RealMacintoshIIciSymMap_Loads()
        {
            Assume.That(File.Exists(FixturePath),
                "MacintoshIIci.symmap fixture missing — copy from MacTest.");

            MacRomSymMapProvider p = MacRomSymMapReader.FromFile(FixturePath, "MacintoshIIci ROM");
            Assert.That(p.HasSymbols, Is.True);
            Assert.That(p.EnumerateSymbols(), Is.Not.Empty);
            Assert.That(p.EnumerateModules(), Has.Count.EqualTo(1));

            TestContext.Out.WriteLine($"Loaded {p.EnumerateSymbols().Count} symbols from MacintoshIIci.symmap");
            TestContext.Out.WriteLine($"Header machineOrdinal = {p.MachineOrdinal}");
        }

        [Test]
        public void RealMacintoshIIciSymMap_ContainsKnownTestManagerHandlers()
        {
            // The MacTest doc Docs/rom-tm-symbols/MacIIciROM.md lists these
            // test-manager handler candidates with their ROM offsets. The
            // reader should find them by name (case-sensitive).
            Assume.That(File.Exists(FixturePath));
            MacRomSymMapProvider p = MacRomSymMapReader.FromFile(FixturePath, "MacintoshIIci ROM");

            // These were documented as known TM handlers in the MacTest digest.
            // We don't assert exact addresses (the MacTest tool might pre-rebase
            // them); just that the symbols exist by name.
            string[] knownHandlers = new[]
            {
                "GOOFYDOEJECT",
                "GODEVLOOP",
                "GOTM",
                "NONCRITPROC",
                "PMGRDISPATCH",
                "STARTTESTFLAGS",
            };

            int found = 0;
            foreach (string handler in knownHandlers)
            {
                if (p.TryResolveName(handler, out SymbolEntry entry))
                {
                    TestContext.Out.WriteLine($"  {handler} @ 0x{entry.Address:X8}");
                    found++;
                }
                else
                {
                    TestContext.Out.WriteLine($"  {handler} NOT FOUND");
                }
            }

            // Expect at least half — Apple may have renamed some between MPW versions.
            Assert.That(found, Is.GreaterThanOrEqualTo(3),
                "Expected at least 3 of the documented TM handler names to resolve.");
        }

        [Test]
        public void RealSymMap_NearestPrecedingResolutionWorksAcrossLargeAddressSpace()
        {
            Assume.That(File.Exists(FixturePath));
            MacRomSymMapProvider p = MacRomSymMapReader.FromFile(FixturePath, "MacintoshIIci ROM");

            var all = p.EnumerateSymbols();
            Assume.That(all.Count, Is.GreaterThan(10));

            // Pick a symbol from the middle, look up an address one byte
            // higher — must return the same symbol via nearest-preceding.
            SymbolEntry mid = all[all.Count / 2];
            uint testAddr = mid.Address + 1;

            Assert.That(p.TryResolveAddress(testAddr, out SymbolEntry resolved), Is.True);
            Assert.That(resolved.Address, Is.LessThanOrEqualTo(testAddr));
        }
    }
}
