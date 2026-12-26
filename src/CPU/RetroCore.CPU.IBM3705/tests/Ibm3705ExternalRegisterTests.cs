//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>The CCU registers of Input and Output (GC30-3004-6 pages B-38 to B-46) and the CRC.</summary>
    [TestFixture]
    public sealed class Ibm3705ExternalRegisterTests
    {
        /// <summary>Input X'70' of every size in the table of page B-38.</summary>
        [TestCase(Ibm3705Model.Ibm3704, 16, 0x1000, 16)]
        [TestCase(Ibm3705Model.Ibm3704, 32, 0x2000, 16)]
        [TestCase(Ibm3705Model.Ibm3704, 48, 0x3000, 16)]
        [TestCase(Ibm3705Model.Ibm3704, 64, 0x4000, 16)]
        [TestCase(Ibm3705Model.Ibm3705I, 16, 0x1000, 16)]
        [TestCase(Ibm3705Model.Ibm3705I, 48, 0x3000, 16)]
        [TestCase(Ibm3705Model.Ibm3705I, 80, 0x5000, 18)]
        [TestCase(Ibm3705Model.Ibm3705I, 112, 0x7000, 18)]
        [TestCase(Ibm3705Model.Ibm3705I, 144, 0x9000, 18)]
        [TestCase(Ibm3705Model.Ibm3705I, 176, 0xB000, 18)]
        [TestCase(Ibm3705Model.Ibm3705I, 208, 0xD000, 18)]
        [TestCase(Ibm3705Model.Ibm3705I, 240, 0xF000, 18)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 32, 0x0200, 16)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 64, 0x0400, 16)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 96, 0x0600, 18)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 128, 0x0800, 18)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 160, 0x0A00, 18)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 192, 0x0C00, 18)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 224, 0x0E00, 18)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 256, 0x1000, 18)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsJToL, 320, 0x1401, 20)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsJToL, 384, 0x1801, 20)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsJToL, 448, 0x1C01, 20)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsJToL, 512, 0x2001, 20)]
        public void Storage_size(Ibm3705Model model, int storageK, int code, int addressBits)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(model, (uint)storageK * 1024, 4);
            Assert.That(f.In(0x70), Is.EqualTo((uint)code));
            Assert.That(f.Cpu.Profile.AddressBits, Is.EqualTo(addressBits));
        }

        /// <summary>Sizes IBM did not make.</summary>
        [TestCase(Ibm3705Model.Ibm3704, 80)]
        [TestCase(Ibm3705Model.Ibm3705I, 32)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 288)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsJToL, 352)]
        public void Sizes_not_made(Ibm3705Model model, int storageK)
        {
            Assert.That(() => Ibm3705ModelProfile.Create(model, (uint)storageK * 1024), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        /// <summary>The panel switches (byte X kept) and the function select switch.</summary>
        [Test]
        public void Panel()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(4);
            f.Cpu.SetPanelSwitches(0x3ABCD);
            f.Cpu.SetFunctionSelect(0x0040);
            Assert.That(f.In(0x71), Is.EqualTo(0x3ABCDu));
            Assert.That(f.In(0x72), Is.EqualTo(0x0040u));
        }

        /// <summary>The display registers keep byte X and light Program Display.</summary>
        [Test]
        public void Displays()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(4);
            f.Out(0x71, 0x21234);
            Assert.That(f.State.Display1, Is.EqualTo(0x21234u));
            Assert.That(f.State.ProgramDisplay, Is.True);
            f.Out(0x72, 0x35678);
            Assert.That(f.State.Display2, Is.EqualTo(0x35678u));
        }

        /// <summary>X'75' and X'78' give zeros; the outputs that do nothing do nothing.</summary>
        [Test]
        public void Registers_without_function()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(4);
            Assert.That(f.In(0x75), Is.Zero);
            Assert.That(f.In(0x78), Is.Zero);
            Ibm3705State before = f.State;
            f.Out(0x74, 0);
            f.Out(0x75, 0);
            f.Out(0x76, 0);
            f.Out(0x7B, 0);
            Assert.That(f.State.Requests7E, Is.EqualTo(before.Requests7E));
            Assert.That(f.State.Requests7F, Is.EqualTo(before.Requests7F));
            Assert.That(f.State.Masks, Is.EqualTo(before.Masks));
        }

        /// <summary>Input X'76' and X'77' are the adapters' request words.</summary>
        [Test]
        public void Adapter_requests()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(1);
            f.Cpu.SetAdapterRequests(0x4400, 0x4088);
            Assert.That(f.In(0x76), Is.EqualTo(0x4400u));
            Assert.That(f.In(0x77), Is.EqualTo(0x4088u));
        }

        /// <summary>Output X'70' stops until a reset.</summary>
        [Test]
        public void Hard_stop()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(4);
            f.Out(0x70, 0);
            Assert.That(f.Cpu.StopMode, Is.EqualTo(StopMode.STOP));
            Assert.That(f.Cpu.ExecuteOne(), Is.Zero);
            f.Cpu.Reset();
            Assert.That(f.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        /// <summary>Output X'79' sets the level 5 latches when bit 0.5 is 0; Input X'79' shows them.</summary>
        [TestCase(0x0000u, 0u)]
        [TestCase(0x0100u, 1u)]
        [TestCase(0x0200u, 2u)]
        [TestCase(0x0300u, 3u)]
        [TestCase(0x0400u, 3u)]
        public void Level_five_latches(uint value, uint latches)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(4);
            f.State.Conditions[5] = 3;
            f.Out(0x79, value);
            Assert.That(f.State.Conditions[5], Is.EqualTo(latches));
            Assert.That((f.In(0x79) >> 8) & 3, Is.EqualTo(latches));
        }

        /// <summary>Input X'79': the model bits.</summary>
        [TestCase(Ibm3705Model.Ibm3704, 64, 0x0004u)]
        [TestCase(Ibm3705Model.Ibm3705I, 48, 0x0000u)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 256, 0x0008u)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsJToL, 512, 0x0408u)]
        public void Utility_model_bits(Ibm3705Model model, int storageK, uint value)
        {
            Assert.That(Ibm3705TestFixture.Create(model, (uint)storageK * 1024, 4).In(0x79), Is.EqualTo(value));
            Assert.That(Ibm3705TestFixture.Create(model, (uint)storageK * 1024, 1).In(0x79), Is.EqualTo(value | 1), "level 1: no IPL escape jumper");
        }

        /// <summary>Test mode, bypass and what resetting test mode resets.</summary>
        [Test]
        public void Test_mode()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(2);
            f.Out(0x77, 0x0200);
            Assert.That(f.In(0x7F), Is.EqualTo((uint)Ibm3705Requests.DiagnosticL2));
            f.Out(0x77, 0x0100);
            Assert.That(f.In(0x7F), Is.Zero);
            f.Out(0x77, 0x0200);
            f.Out(0x79, 0x0408);
            Assert.That(f.State.BypassCheckStop, Is.True);
            f.Out(0x79, 0x0404);
            Assert.That(f.State.BypassCheckStop, Is.False);
            f.Out(0x79, 0x0408);
            f.Out(0x79, 0x0410);
            Assert.That(f.State.TestMode, Is.False);
            Assert.That(f.State.BypassCheckStop, Is.False);
            Assert.That(f.State.Masks & Ibm3705Requests.MaskAdapterL1, Is.Zero);
            Assert.That(f.In(0x7F), Is.Zero);

            // Without test mode: no diagnostic request, no bypass, X'78' ignored.
            f.Out(0x77, 0x0200);
            Assert.That(f.In(0x7F), Is.Zero);
            f.Out(0x79, 0x0408);
            Assert.That(f.State.BypassCheckStop, Is.False);
            f.Out(0x78, 0xFFFF);
            f.Out(0x79, 0x0420);
            Assert.That(f.State.TestMode, Is.True);
        }

        /// <summary>The diagnostics are not built and say so.</summary>
        [TestCase(0x78, 0x0000)]
        [TestCase(0x79, 0x1400)]
        [TestCase(0x77, 0x0800)]
        [TestCase(0x7A, 0x0000)]
        public void Not_built(int external, int value)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(4);
            Assert.That(() => f.Out(external, (uint)value), Throws.TypeOf<NotSupportedException>());
            Assert.That(f.Cpu.StopMode, Is.EqualTo(StopMode.CRASHED));
            Assert.That(f.Cpu.LastStopReason, Does.Contain("not built"));
        }

        /// <summary>The panel and address compare requests and the IPL request, reset by Output X'77'.</summary>
        [Test]
        public void Request_resets()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(1);
            f.Cpu.PressInterrupt();
            f.Cpu.RaiseAddressCompare();
            f.Cpu.RaiseIplRequest();
            Assert.That(f.In(0x7E), Is.EqualTo(0x0082u));
            Assert.That(f.In(0x7F), Is.EqualTo(0x0200u));
            f.Out(0x77, 0x2000);
            Assert.That(f.In(0x7F), Is.Zero);
            f.Out(0x77, 0x0008);
            Assert.That(f.In(0x7E), Is.EqualTo(0x0002u));
            f.Out(0x77, 0x8000);
            Assert.That(f.In(0x7E), Is.Zero);
            f.State.Requests7F = Ibm3705Requests.SvcL4;
            f.Out(0x77, 0x0001);
            Assert.That(f.In(0x7F), Is.Zero);
        }

        /// <summary>The IPL request starts level 1 at X'0010' (phase 3).</summary>
        [Test]
        public void Ipl_phase_three_starts_level_one()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(0);
            f.Load(0x10, 0x0082);
            f.Cpu.RaiseIplRequest();
            f.Cpu.ExecuteOne();
            Assert.That(f.State.Level, Is.EqualTo(1));
            Assert.That(f.Cpu.Registers.PC, Is.EqualTo(0x12u));
            Assert.That(f.State.Load, Is.True);
        }

        /// <summary>The cycle utilization counter: a flag and one for every 8 utilized cycles; idle cycles do not count.</summary>
        [Test]
        public void Cycle_utilization_counter()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(Ibm3705Model.Ibm3705IIModelsJToL, 512 * 1024, 4);
            f.Out(0x7A, 0);
            f.State.UtilizedCycles = 0;
            for (int i = 0; i < 16; i++) f.Run(0xA800);
            Assert.That(f.In(0x7A), Is.EqualTo(0x8002u));
            f.Out(0x7A, 0);
            Assert.That(f.In(0x7A), Is.EqualTo(0x8000u));
            f = Ibm3705TestFixture.Create(Ibm3705Model.Ibm3705IIModelsJToL, 512 * 1024, 0);
            for (int i = 0; i < 100; i++) f.Cpu.ExecuteOne();
            Assert.That(f.State.UtilizedCycles, Is.Zero);
        }

        /// <summary>A model without the counter: bit 0.0 is 0 with P and Q zero; nothing more is known.</summary>
        [Test]
        public void No_cycle_utilization_counter()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(4);
            Assert.That(f.In(0x7A), Is.Zero);
            f.State.CrcRemainder = 1;
            Assert.That(() => f.In(0x7A), Throws.TypeOf<NotSupportedException>());
        }

        /// <summary>
        /// The SDLC example of GA27-3093-2 figure B-1: X'FFFF', then X'9E' and X'19'; the
        /// remainder of the frame with its check bytes is always X'F0B8'.
        /// </summary>
        [Test]
        public void Sdlc_crc_example()
        {
            Assert.That(Ibm3705Crc.Sdlc(0xFFFF, 0x9E), Is.EqualTo(0x7270));
            Assert.That(Ibm3705Crc.Sdlc(0x7270, 0x19), Is.EqualTo(0xFEB5));
            const ushort check = 0xFEB5 ^ 0xFFFF;
            ushort remainder = Ibm3705Crc.Sdlc(0xFEB5, (byte)(check & 0xFF));
            Assert.That(Ibm3705Crc.Sdlc(remainder, (byte)(check >> 8)), Is.EqualTo(0xF0B8));
        }

        /// <summary>CRC-16 by long division of the message polynomial by X16+X15+X2+1 (GA27-3004-2 page 9).</summary>
        [TestCase("01")]
        [TestCase("C1C2C3")]
        [TestCase("1070FF00")]
        public void Bsc_crc_is_the_remainder_of_the_division(string message)
        {
            byte[] bytes = Convert.FromHexString(message);
            ushort crc = 0;
            for (int i = 0; i < bytes.Length; i++) crc = Ibm3705Crc.Bsc(crc, bytes[i]);

            // The bits in line order (low-order bit of a character first), then 16 zeros, divided.
            int total = (bytes.Length * 8) + 16;
            bool[] bits = new bool[total];
            for (int i = 0; i < bytes.Length * 8; i++) bits[i] = ((bytes[i / 8] >> (i % 8)) & 1) != 0;
            for (int i = 0; i < bytes.Length * 8; i++)
            {
                if (!bits[i]) continue;
                bits[i] ^= true;
                bits[i + 1] ^= true;
                bits[i + 14] ^= true;
                bits[i + 16] ^= true;
            }

            ushort expected = 0;
            for (int i = 0; i < 16; i++)
            {
                // The first bit after the division is X15, the low-order bit of the register.
                if (bits[total - 16 + i]) expected |= (ushort)(1 << i);
            }

            Assert.That(crc, Is.EqualTo(expected));
        }

        /// <summary>Through the instructions: LH loads P, OUT loads Q, Input X'7B' and X'7C' give the checks.</summary>
        [Test]
        public void Crc_through_the_instructions()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(3);
            f.Load(0x0700, 0xFFFF);
            f.Run(0x0301);
            f.Out(0x76, 0x1239E);
            Assert.That(f.In(0x7C), Is.EqualTo(0x7270u));
            Assert.That(f.In(0x7B), Is.EqualTo((uint)Ibm3705Crc.Bsc(0xFFFF, 0x9E)));
            Assert.That(f.In(0x7B), Is.Not.EqualTo(0x7270u));
        }

        /// <summary>An adapter answers X'40' to X'6F'.</summary>
        [Test]
        public void Adapters_answer()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(1);
            OneRegister adapter = new OneRegister();
            f.Cpu.Adapters = adapter;
            f.Out(0x57, 0x2ABCD);
            Assert.That(adapter.Value, Is.EqualTo(0xABCD));
            Assert.That(f.In(0x57), Is.EqualTo(0xABCDu));
            f.Out(0x77, 0x8000);
            Assert.That(adapter.NotInitializedResets, Is.EqualTo(1));
            f.Cpu.Reset();
            Assert.That(adapter.Resets, Is.EqualTo(1));
        }

        /// <summary>An adapter with one register, X'57'.</summary>
        private sealed class OneRegister : IIbm3705Adapters
        {
            /// <summary>Gets the register.</summary>
            public ushort Value { get; private set; }

            /// <summary>Gets how often the not-initialized state was reset.</summary>
            public int NotInitializedResets { get; private set; }

            /// <summary>Gets the general resets.</summary>
            public int Resets { get; private set; }

            /// <inheritdoc/>
            public bool TryInput(int externalRegister, out ushort value)
            {
                value = Value;
                return externalRegister == 0x57;
            }

            /// <inheritdoc/>
            public bool TryOutput(int externalRegister, ushort value)
            {
                Value = value;
                return externalRegister == 0x57;
            }

            /// <inheritdoc/>
            public void ResetNotInitialized() => NotInitializedResets++;

            /// <inheritdoc/>
            public void GeneralReset() => Resets++;
        }
    }
}
