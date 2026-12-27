//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    /// <summary>
    /// The CPU parameter the 3RMICV reply carries in its second halfword.
    /// </summary>
    /// <remarks>
    /// <para><b>Where the value comes from</b></para>
    /// The B30 microcode's <c>CPU_READ</c> sends AIB command 3 (@017132), reads the ACCP's
    /// answer from AOB (@017136) and stores it in <c>srf[0o2015]</c> (@017137). That cell is
    /// what <c>MSG_VERSRD</c> @015330-015334 returns. <c>CPUMOD08</c> @017244 requires the
    /// answer to be 070B, so on an ND-5800 the parameter is 0x0038.
    /// <para><b>The defect these guard</b></para>
    /// The station used to return 0x03E1 (001741B), the <c>CPUMOD08</c> constant, which the
    /// microcode writes to <c>srf[0o2014]</c> instead. SINTRAN's NUCLEUS server reads bits 0-3 of
    /// the parameter as the ND-5000 model and refused digit 1 with error 101035B, so Backup
    /// Manager could not reach a streamer on an ND-5000.
    /// </remarks>
    [TestFixture]
    public sealed class Nd5000CpuParameterTests
    {
        /// <summary>
        /// With no command-3 answer configured, the control store's packed model byte is the
        /// parameter - for a 5800, 5500 and 5700 image alike.
        /// </summary>
        /// <param name="modelByte">The control store's word-7 packed model byte.</param>
        [TestCase((byte)0x38)]
        [TestCase((byte)0x25)]
        [TestCase((byte)0x27)]
        public void ControlStoreModelByteIsTheParameter(byte modelByte)
        {
            bool found = OctobusND5000Station.TryCpuParForModelByte(0, modelByte, out ushort cpupar);

            Assert.That(found, Is.True);
            Assert.That(cpupar, Is.EqualTo((ushort)modelByte));
        }

        /// <summary>
        /// A configured ACCP command-3 answer wins over the control store, because that answer
        /// is what the microcode reads (CPUMOD02 lets a 5200 image run on a larger machine).
        /// </summary>
        [Test]
        public void AccpAnswerWinsOverControlStore()
        {
            bool found = OctobusND5000Station.TryCpuParForModelByte(0x0025, 0x12, out ushort cpupar);

            Assert.That(found, Is.True);
            Assert.That(cpupar, Is.EqualTo((ushort)0x0025));
        }

        /// <summary>
        /// An ND-5800's parameter carries model digit 8 in bits 0-3, which is what the NUCLEUS
        /// server checks. The old 0x03E1 carried digit 1.
        /// </summary>
        [Test]
        public void Nd5800ParameterCarriesModelEight()
        {
            OctobusND5000Station.TryCpuParForModelByte(0, 0x38, out ushort cpupar);

            Assert.That(cpupar & 0x0F, Is.EqualTo(8));
            Assert.That(cpupar, Is.Not.EqualTo((ushort)0x03E1));
        }

        /// <summary>
        /// Neither source names a model: nothing is returned, so the caller keeps its value.
        /// </summary>
        [Test]
        public void NoModelGivesNoParameter()
        {
            bool found = OctobusND5000Station.TryCpuParForModelByte(0, 0, out ushort cpupar);

            Assert.That(found, Is.False);
            Assert.That(cpupar, Is.EqualTo((ushort)0));
        }
    }
}
