//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Base;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;
using RetroCore.Desktop.Themes;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    using SystemBus = RetroCore.SystemBus.SystemBus;
    /// <summary>
    /// Covers the MMU inspector against a machine whose CPU is the MMU (the RISC-V shape): the MMU
    /// is found and named, its mappings and status are shown, a changed mapping is detected on
    /// refresh, and the translate box answers through the MMU.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MmuInspectorWindowTests
    {
        /// <summary>
        /// A CPU that is also an MMU, with a mapping the test can move.
        /// </summary>
        private sealed class MmuCpu : CpuBase, IMmuInspectable
        {
            public ulong Block0 = 0x38000;

            public MmuCpu(ISystemBus bus) : base(bus) { }

            public string MmuName => "Test MMU";
            public bool MmuEnabled => true;

            public IReadOnlyList<MmuStatusEntry> GetMmuStatus()
            {
                return new[] { new MmuStatusEntry("Enabled", "yes"), new MmuStatusEntry("Task", "0") };
            }

            public IReadOnlyList<MmuMappingEntry> GetMmuMappings()
            {
                return new[]
                {
                    new MmuMappingEntry(0x0000, 0x1FFF, Block0, "RAM", "block " + (Block0 >> 13)),
                    new MmuMappingEntry(0x2000, 0x3FFF, 0x3A000, "RAM", "block 29"),
                };
            }

            public bool TryTranslateForDebug(ulong logicalAddress, out MmuTranslationResult result)
            {
                if (logicalAddress < 0x2000)
                {
                    result = new MmuTranslationResult(true, Block0 + logicalAddress, "RAM", "block " + (Block0 >> 13));
                    return true;
                }

                result = new MmuTranslationResult(false, 0, "unmapped", "no block");
                return false;
            }
        }

        private sealed class MmuMachine : StubMachine
        {
            public readonly MmuCpu MmuCpu;

            public MmuMachine(SystemBus bus, MmuCpu cpu) : base(bus, cpu)
            {
                MmuCpu = cpu;
            }
        }

        private static (EmulationEngine engine, MmuMachine machine) EngineWithMmu()
        {
            SystemBus bus = new SystemBus();
            MmuCpu cpu = new MmuCpu(bus);
            MmuMachine machine = new MmuMachine(bus, cpu);
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            return (engine, machine);
        }

        private static void Layout(MmuInspectorWindow window)
        {
            window.Show();
            window.Measure(new global::Avalonia.Size(960, 640));
            window.Arrange(new global::Avalonia.Rect(0, 0, 960, 640));
        }

        [AvaloniaTest]
        public void TheMmuOnTheCpuIsFoundNamedAndShown()
        {
            (EmulationEngine engine, MmuMachine _) = EngineWithMmu();
            MmuInspectorWindow window = new MmuInspectorWindow(engine);
            try
            {
                Layout(window);
                Assert.That(window.MmuNames, Is.EqualTo(new[] { "Test MMU" }));
                MmuSnapshot? snap = window.CurrentSnapshot;
                Assert.That(snap, Is.Not.Null, "the first MMU is selected and read as soon as the window opens");
                Assert.That(snap!.Mappings.Count, Is.EqualTo(2));
                Assert.That(snap.Status.Count, Is.EqualTo(2));
                Assert.That(snap.Enabled, Is.True);
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void ARefreshSeesAMovedMapping()
        {
            (EmulationEngine engine, MmuMachine machine) = EngineWithMmu();
            MmuInspectorWindow window = new MmuInspectorWindow(engine);
            try
            {
                Layout(window);
                MmuSnapshot before = window.CurrentSnapshot!;
                machine.MmuCpu.Block0 = 0x3C000;
                window.Refresh();
                MmuSnapshot after = window.CurrentSnapshot!;
                Assert.That(after.Mappings[0].PhysicalStart, Is.EqualTo(0x3C000UL));
                Assert.That(after.MappingChangedSince(before, 0), Is.True);
                Assert.That(after.MappingChangedSince(before, 1), Is.False);
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void TheTranslateBoxAnswersThroughTheMmu()
        {
            (EmulationEngine engine, MmuMachine _) = EngineWithMmu();
            MmuInspectorWindow window = new MmuInspectorWindow(engine);
            try
            {
                Layout(window);
                window.TranslateText("0x0400");
                Assert.That(window.TranslateResultText, Does.Contain("0x038400"), "0x400 inside block 0 at 0x38000");
                Assert.That(window.TranslateResultText, Does.Contain("RAM"));

                window.TranslateText("$5000");
                Assert.That(window.TranslateResultText, Does.Contain("not mapped"));

                window.TranslateText("hello");
                Assert.That(window.TranslateResultText, Does.StartWith("Not an address"));
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void AMachineWithoutAnMmuSaysSo_AndTheCapabilityScanAgrees()
        {
            SystemBus bus = new SystemBus();
            StubMachine machine = new StubMachine(bus);
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            MmuInspectorWindow window = new MmuInspectorWindow(engine);
            try
            {
                Layout(window);
                Assert.That(window.MmuNames.Count, Is.EqualTo(0));
                Assert.That(window.CurrentSnapshot, Is.Null);
                Assert.That(MmuInspection.HasAny(machine.Cpu, machine.Bus), Is.False, "this is the scan behind the HasMmu menu gate");
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void TheWindowBackgroundFollowsTheTheme()
        {
            Color dark = BackgroundUnder(BuiltInThemes.Dark);
            Color light = BackgroundUnder(BuiltInThemes.Light);
            Assert.That(dark, Is.Not.EqualTo(light));
        }

        private static Color BackgroundUnder(ThemeDefinition theme)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);
            EmulationEngine engine = new EmulationEngine();
            MmuInspectorWindow window = new MmuInspectorWindow(engine);
            try
            {
                Layout(window);
                ISolidColorBrush? brush = window.Background as ISolidColorBrush;
                Assert.That(brush, Is.Not.Null);
                return brush!.Color;
            }
            finally
            {
                window.Close();
            }
        }
    }
}
