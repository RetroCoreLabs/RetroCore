//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Reflection;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Catalogue;
using RetroCore.Hosting.Machines.Tests.Samples;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    [TestFixture]
    public sealed class MachineCatalogueScannerTests
    {
        private static Assembly TestAssembly => typeof(FakeZ80Machine).Assembly;

        [Test]
        public void Scan_Finds_Decorated_Machines_And_Skips_Undecorated()
        {
            List<MachineCatalogueEntry> entries = MachineCatalogueScanner.ScanAssembly(TestAssembly);

            Assert.That(FindById(entries, "fakez80"), Is.Not.Null, "FakeZ80Machine should appear");
            Assert.That(FindById(entries, "fake6502"), Is.Not.Null, "Fake6502Machine should appear");

            // NotAMachine has no [Machine] attribute — must not appear.
            for (int i = 0; i < entries.Count; i++)
            {
                Assert.That(entries[i].MachineTypeFullName, Is.Not.EqualTo(typeof(NotAMachine).FullName),
                    "Undecorated class must not appear");
            }
        }

        [Test]
        public void Scan_Skips_Abstract_Types_Even_When_Decorated()
        {
            List<MachineCatalogueEntry> entries = MachineCatalogueScanner.ScanAssembly(TestAssembly);

            for (int i = 0; i < entries.Count; i++)
            {
                Assert.That(entries[i].MachineTypeFullName, Is.Not.EqualTo(typeof(FakeAbstractMachine).FullName),
                    "Abstract decorated class must not appear");
                Assert.That(entries[i].Id, Is.Not.EqualTo("fakeabstract"),
                    "Abstract machine Id must not appear");
            }
        }

        [Test]
        public void Scan_Populates_Catalogue_Fields_From_Attribute()
        {
            List<MachineCatalogueEntry> entries = MachineCatalogueScanner.ScanAssembly(TestAssembly);
            MachineCatalogueEntry? e = FindById(entries, "fakez80");

            Assert.That(e, Is.Not.Null);
            Assert.That(e!.DisplayName, Is.EqualTo("Fake Z80 Machine"));
            Assert.That(e.Family, Is.EqualTo("Z80"));
            Assert.That(e.Vendor, Is.EqualTo("Fictional Hardware Corp."));
            Assert.That(e.ShortDescription, Is.EqualTo("Fake Z80 machine used only by the catalogue tests."));
            Assert.That(e.DefaultStartupScript, Is.EqualTo("scripts/fakez80.ini"));
            Assert.That(e.Tags, Is.EquivalentTo(new[] { "fake", "micro", "z80" }));
            Assert.That(e.ScreenWidth, Is.EqualTo(320));
            Assert.That(e.ScreenHeight, Is.EqualTo(200));
            Assert.That(e.MachineTypeFullName, Is.EqualTo(typeof(FakeZ80Machine).FullName));
        }

        [Test]
        public void Scan_Falls_Back_To_FolderName_When_Id_Blank()
        {
            List<MachineCatalogueEntry> entries = MachineCatalogueScanner.ScanAssembly(TestAssembly);
            MachineCatalogueEntry? e = FindById(entries, "FallbackId");

            Assert.That(e, Is.Not.Null, "Should use FolderName as Id when Id is blank");
            Assert.That(e!.DisplayName, Is.EqualTo("Fallback Id Machine"), "Should use WindowTitle as DisplayName when DisplayName is blank");
        }

        [Test]
        public void Scan_Reports_FilesPresent_True_When_No_Required_Files()
        {
            List<MachineCatalogueEntry> entries = MachineCatalogueScanner.ScanAssembly(TestAssembly);
            MachineCatalogueEntry? e = FindById(entries, "fakez80");

            Assert.That(e, Is.Not.Null);
            // FakeZ80Machine declares no RequiredFiles — FilesPresent must be true.
            Assert.That(e!.FilesPresent, Is.True);
        }

        [Test]
        public void Scan_Uses_Supplied_AssemblyPath_When_Explicit()
        {
            const string madeUpPath = @"C:\fake\path\FakeMachine.dll";
            List<MachineCatalogueEntry> entries = MachineCatalogueScanner.ScanAssembly(TestAssembly, madeUpPath);
            MachineCatalogueEntry? e = FindById(entries, "fakez80");

            Assert.That(e, Is.Not.Null);
            Assert.That(e!.AssemblyPath, Is.EqualTo(madeUpPath));
        }

        private static MachineCatalogueEntry? FindById(List<MachineCatalogueEntry> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Id, id, System.StringComparison.OrdinalIgnoreCase)) return list[i];
            }
            return null;
        }
    }
}
