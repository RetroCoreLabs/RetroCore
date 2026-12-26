//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Catalogue;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The hosts find machines with <see cref="MachineCatalogueScanner"/>: every scenario must be
/// listed under its own ID, and the abstract base not at all.
/// </summary>
[TestFixture]
public class RiscVCatalogueTests
{
    [Test]
    public void EveryScenario_IsInTheCatalogue_TheBaseIsNot()
    {
        List<MachineCatalogueEntry> entries = MachineCatalogueScanner.ScanAssembly(typeof(RiscVVirt).Assembly);
        List<string> ids = new List<string>();
        for (int i = 0; i < entries.Count; i++) ids.Add(entries[i].Id);
        Assert.That(ids, Is.EquivalentTo(new[] { "riscv32-bare", "riscv32-rtos", "riscv64-xv6", "riscv64-nuttx", "riscv64-linux", "riscv64-linux-screen", "riscv64-debian", "riscv64-debian-desktop" }));
        for (int i = 0; i < entries.Count; i++)
        {
            Assert.That(entries[i].FolderName, Is.EqualTo("RiscV"));
        }
    }
}
