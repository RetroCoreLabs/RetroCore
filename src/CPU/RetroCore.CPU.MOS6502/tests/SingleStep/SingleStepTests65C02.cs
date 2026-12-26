//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// WDC 65C02 (CMOS) conformance suite — the gate that catches CMOS-only bugs
// like opcode $89 (BIT #immediate) silently running as a NOP. Drives the
// SingleStepTests/65x02 wdc65c02/v1 corpus against a CMOS_65C02 CPU.
//

using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.SingleStep
{
    /// <summary>
    /// WDC 65C02 conformance suite — drives the SingleStepTests/65x02
    /// <c>wdc65c02/v1</c> corpus against a <see cref="CpuLevel6502.CMOS_65C02"/>
    /// CPU. One generated test per opcode (256), each running all ~10000 vectors
    /// in that opcode's file. Reuses the shared <see cref="SingleStepTestsBase"/>
    /// driver; only the variant, data sub-folder, download URL, and env override
    /// differ from the NMOS suite.
    /// </summary>
    [TestFixture]
    [Category("SingleStep")]
    [Category("SingleStep65C02")]
    public sealed class SingleStepTests65C02 : SingleStepTestsBase
    {
        /// <inheritdoc/>
        protected override CpuLevel6502 CpuLevel => CpuLevel6502.CMOS_65C02;
        /// <inheritdoc/>
        protected override string DataSubfolder => "wdc65c02";
        /// <inheritdoc/>
        protected override string DownloadBaseUrl => TestDataDownloader.Cmos65C02BaseUrl;
        /// <inheritdoc/>
        protected override string EnvOverrideVar => "RETROCORE_65C02_TESTDATA";

        [Test]
        [Order(0)]
        public void Smoke_RunnerLoadsAndExecutesAtLeastOneCase() => SmokeImpl();

        [TestCaseSource(typeof(SingleStepTestsBase), nameof(AllOpcodeHexValues))]
        [Order(10)]
        [Explicit("Full Tom Harte corpus — 256 opcodes x 10000 vectors; on-demand download. Run explicitly, not in the default CI loop.")]
        public void TomHarte_Opcode(string opcodeHex) => RunOpcodeImpl(opcodeHex);

        [Test]
        [Order(20)]
        [Explicit("Informational — surveys per-opcode bus-cycle accuracy against the Tom Harte cycles array.")]
        public void Survey_CycleAccuracy() => SurveyCyclesImpl();
    }
}
