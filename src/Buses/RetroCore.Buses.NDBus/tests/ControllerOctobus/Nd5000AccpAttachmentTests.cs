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
    /// Joining a REAL ACCP - an MC68000 running the dumped ND-324716 firmware - to an
    /// ND-5000 station.
    /// </summary>
    /// <remarks>
    /// Nothing outside the ACCP package ever constructed an <c>AccpMachine</c>, so the real
    /// firmware ran only in its own tests. These prove the join from the ND-100 side: the
    /// firmware boots, and the control store it loads is the one the station reads.
    /// </remarks>
    [TestFixture]
    public sealed class Nd5000AccpAttachmentTests
    {
        [Test]
        public void Attachment_BootsTheRealFirmware()
        {
            // RomPath null is not "no firmware" - the ND-324716 image ships in the repository
            // as Rom.AccpRom.Octo and is what the machine boots by default.
            OctobusND5000Station station = new OctobusND5000Station();
            Nd5000AccpAttachment accp = Nd5000AccpAttachment.Create(station);

            bool sawPrompt = false;
            for (int i = 0; i < 40; i++)
            {
                accp.Machine.Run(1024 * 1024);
                if (accp.Machine.ConsoleText.Contains("ACCP:"))
                {
                    sawPrompt = true;
                    break;
                }
            }

            Assert.That(sawPrompt, Is.True,
                "the real firmware never reached its ACCP: prompt - console was: " + accp.Machine.ConsoleText);
        }

        [Test]
        public void Attachment_GivesTheStationTheSameControlStore()
        {
            OctobusND5000Station station = new OctobusND5000Station();
            Nd5000AccpAttachment accp = Nd5000AccpAttachment.Create(station);

            // Write through the shared store and read it back through the station. If the
            // attachment handed the station a different store this reads zeros.
            accp.ControlStore.WriteWord(7, 0x1122334455667788UL, 0x99AABBCCDDEE0038UL);

            ushort[]? w = station.ControlStoreWord(7);

            Assert.That(w, Is.Not.Null, "the station has no control store after attachment");
            Assert.Multiple(() =>
            {
                Assert.That(w![0], Is.EqualTo((ushort)0x1122));
                Assert.That(w[7], Is.EqualTo((ushort)0x0038),
                    "the packed CPU-model byte must come from the store the ACCP owns");
                Assert.That(accp.Sink.Store, Is.SameAs(accp.ControlStore),
                    "the sink must write the same store the attachment exposes");
            });
        }

        [Test]
        public void MicrowordLoadedByTheAccp_IsWhatTheCpuWouldExecute()
        {
            // The end of the chain: ACCP -> sink -> control store -> decoded cache -> CPU.
            // The CPU is built FIRST so its cache is decoded from an empty store; if the load
            // did not invalidate it, the CPU would keep executing the old (zero) microword and
            // look entirely healthy doing so.
            OctobusND5000Station station = new OctobusND5000Station();
            Nd5000AccpAttachment accp = Nd5000AccpAttachment.Create(station);

            var cpu = accp.CreateSharedCpu();

            const int Address = 0x0100;
            Assert.That(cpu.Cs.Hi[Address], Is.EqualTo(0UL), "precondition: nothing loaded yet");

            accp.ControlStore.WriteWord(Address, 0x1122334455667788UL, 0x99AABBCCDDEEF001UL);

            Assert.Multiple(() =>
            {
                Assert.That(cpu.Cs.Hi[Address], Is.EqualTo(0x1122334455667788UL),
                    "the CPU is not executing from the store the ACCP loads");
                Assert.That(cpu.Cs.Lo[Address], Is.EqualTo(0x99AABBCCDDEEF001UL));
                Assert.That(cpu.Cache.Words[Address].RawHi, Is.EqualTo(0x1122334455667788UL),
                    "the decoded cache went stale - a load after the CPU was built did not invalidate it");
            });
        }

        [Test]
        public void Create_RejectsANullStation()
        {
            Assert.Throws<System.ArgumentNullException>(() => Nd5000AccpAttachment.Create(null!));
        }
    }
}
