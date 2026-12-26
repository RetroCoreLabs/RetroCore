//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Coco;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Phase 0 sanity checks for the <see cref="CocoModelConfigs"/> table — the
    /// single source of per-model hardware facts that drives machine
    /// construction. Locks the table's shape before any machine is built on it.
    /// </summary>
    [TestFixture]
    public class CocoModelConfigTests
    {
        [Test]
        public void For_EveryModel_ReturnsMatchingRow()
        {
            // Each enum value must round-trip to a row whose Model matches the key.
            foreach_index_check(CocoModel.Coco1);
            foreach_index_check(CocoModel.Coco2);
            foreach_index_check(CocoModel.Coco3);
        }

        // Helper kept as an index-based check (no LINQ / no foreach over a query).
        private static void foreach_index_check(CocoModel model)
        {
            CocoModelConfig cfg = CocoModelConfigs.For(model);
            Assert.That(cfg.Model, Is.EqualTo(model), $"row for {model} reports the wrong Model");
            Assert.That(cfg.Id, Is.Not.Empty, $"row for {model} has an empty Id");
            Assert.That(cfg.RamSizeBytes, Is.GreaterThan(0), $"row for {model} has non-positive RAM");
            Assert.That(cfg.CpuClockHz, Is.GreaterThan(0u), $"row for {model} has a zero CPU clock");
        }

        [Test]
        public void Coco3_UsesGime_WhileCoco12UseVdg()
        {
            // The defining hardware split in the family: VDG on 1/2, GIME on 3.
            Assert.That(CocoModelConfigs.For(CocoModel.Coco1).VideoChip, Is.EqualTo(CocoVideoChip.MC6847));
            Assert.That(CocoModelConfigs.For(CocoModel.Coco2).VideoChip, Is.EqualTo(CocoVideoChip.MC6847));
            Assert.That(CocoModelConfigs.For(CocoModel.Coco3).VideoChip, Is.EqualTo(CocoVideoChip.GIME));
        }

        [Test]
        public void Ids_AreUnique()
        {
            string id1 = CocoModelConfigs.For(CocoModel.Coco1).Id;
            string id2 = CocoModelConfigs.For(CocoModel.Coco2).Id;
            string id3 = CocoModelConfigs.For(CocoModel.Coco3).Id;

            Assert.That(id1, Is.Not.EqualTo(id2));
            Assert.That(id1, Is.Not.EqualTo(id3));
            Assert.That(id2, Is.Not.EqualTo(id3));
        }
    }
}
