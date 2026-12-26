//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Threading;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun4m;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The SPARCstation LX through the Avalonia host: it is in the machine list, it starts, the
    /// host loads its PROM, and it runs.
    /// </summary>
    /// <remarks>
    /// The LX has no display yet (its onboard cgsix is not wired), so it is not in
    /// <see cref="AvaloniaHostMachineBootTests"/>. This checks the parts a user meets before the
    /// screen: picking the machine, the deferred PROM load from the media folder, and the CPU
    /// running real PROM code.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class Sun4mLxHostTests
    {
        private const string MachineId = "sun4m-lx";
        private const int BudgetMilliseconds = 20000;

        [Test]
        public void Catalogue_ListsTheLx()
        {
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                MachineCatalogueEntry? entry = host.Catalogue.FindById(MachineId);

                Assert.That(entry, Is.Not.Null, "the Avalonia machine list has no " + MachineId);
                Assert.That(entry!.DisplayName, Is.EqualTo("Sun SPARCstation LX"));
            }
            finally
            {
                host.Shutdown();
            }
        }

        [Test]
        public void MachineStart_LoadsThePromAndRunsIt()
        {
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                host.RunCommand("machine.start " + MachineId);

                bool romLoaded = false;
                bool isLx = false;
                long instructions = 0;
                Stopwatch clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < BudgetMilliseconds && instructions == 0)
                {
                    host.Engine.TryInvoke(() =>
                    {
                        MachineBase? m = host.Engine.CurrentMachine;
                        isLx = m is Sun4mLxMachine;
                        if (m is IDeferredRomMachine deferred) romLoaded = deferred.IsRomLoaded;
                        if (m != null && m.Cpu != null) instructions = m.Cpu.TotalInstructionsExecuted;
                    }, 500);
                    if (instructions == 0) Thread.Sleep(50);
                }

                Assert.That(isLx, Is.True, "machine.start " + MachineId + " did not attach a Sun4mLxMachine");
                Assert.That(romLoaded, Is.True,
                    "the host did not load lx.bin from Documents\\RetroCore\\Machines\\Sun4m\\Roms");
                Assert.That(instructions, Is.GreaterThan(0), "the CPU never ran");
            }
            finally
            {
                host.Shutdown();
            }
        }
    }
}
