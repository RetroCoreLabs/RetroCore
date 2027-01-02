//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.GeneralInstruments
{
    /// <summary>
    /// Takes the byte that the chip puts on the pins of a port.
    /// </summary>
    /// <param name="port">
    /// <see cref="AY38910Constants.PortA"/> or <see cref="AY38910Constants.PortB"/>.
    /// </param>
    /// <param name="value">
    /// The byte.
    /// </param>
    public delegate void AY38910PortWriteHandler(byte port, byte value);

    /// <summary>
    /// Gives the levels on the pins of a port.
    /// </summary>
    /// <param name="port">
    /// <see cref="AY38910Constants.PortA"/> or <see cref="AY38910Constants.PortB"/>.
    /// </param>
    /// <returns>
    /// The byte. A pin that nothing pulls down is a 1.
    /// </returns>
    public delegate byte AY38910PortReadHandler(byte port);

    /// <summary>
    /// The General Instrument AY-3-8910, AY-3-8912 or AY-3-8913 sound generator.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written from these documents, named in the comments by the words in front:
    /// </para>
    ///  - GI: General Instrument, "AY-3-8910/8912 Programmable Sound Generator Data Manual", February 1979.
    ///  - Data sheet: General Instrument, "AY-3-8910, AY-3-8912, AY-3-8913 Programmable Sound Generator", pages 5-18
    ///    to 5-26 of its data book. It is the one that describes the AY-3-8913.
    /// <para>
    /// This file holds the registers and the ports. The sound is in AY38910.Sound.cs, and what the scheduler needs
    /// is in AY38910.Sleep.cs.
    /// </para>
    /// <para>
    /// The first address of the three takes a register number, the second reads and writes that register, and the
    /// third reads it as well.
    /// </para>
    /// <para><b>Where the documents are silent</b></para>
    ///  - What the unused bits of a register give when read. GI's picture of the registers has them hatched (page 8),
    ///    so no storage is assumed for them, and they read as 0.
    ///  - What a read of a port register gives while the port is an output. The part on the port is asked then too;
    ///    with none there, it is the byte last written.
    ///  - What the registers of a port give that the package has no pins for. They behave like a port with nothing
    ///    connected.
    ///  - What the address latch holds after a reset. Register 0 is selected here.
    /// </remarks>
    [Chip(2_000_000,
        Name = "AY-3-8910",
        Manufacturer = "General Instrument",
        Description = "Programmable Sound Generator (PSG) — 3 tone + noise + envelope, and 0, 1 or 2 I/O ports",
        PartNumber = "AY-3-8910",
        Year = 1978,
        Channels = 3,
        HasNoiseGenerator = true,
        HasEnvelopeGenerator = true)]
    [ChipIndirectRegisterMap(typeof(AY38910Register))]
    public partial class AY38910 : ChipBase, ISoundChip, IIODevice, IIndirectRegisterFile
    {
        private const uint LatchAddress = 0;
        private const uint Data = 1;
        private const uint DataToo = 2;

        private const int Enable = (int)AY38910Register.Enable;
        private const int AmplitudeA = (int)AY38910Register.AmpA;
        private const int EnvelopeShape = (int)AY38910Register.EnvShapeCycle;
        private const int PortLatch = (int)AY38910Register.IoPortA;
        private const byte PortAIsOutput = (byte)AY38910EnableBits.IoPortAOutput;

        // Nothing drives the data bus, or a port pin that is an input. The pins have pull-up resistors, "so that when
        // in the input mode, all pins will read normally high" (GI page 14).
        private const byte NothingDriven = 0xFF;

        private readonly byte[] _registers = new byte[AY38910Constants.NumRegisters];
        private readonly uint _startPort;
        private readonly int _ports;

        // The byte last written to the address latch.
        private byte _latched;

        /// <summary>
        /// Puts the chip on three addresses.
        /// </summary>
        /// <param name="startPort">
        /// The first address.
        /// </param>
        /// <param name="name">
        /// The name shown in logs and chip lists.
        /// </param>
        /// <param name="cpuFrequencyHz">
        /// Twice the clock of the chip. <see cref="Tick"/> is one clock of the chip, so it is called at half this rate.
        /// </param>
        /// <param name="audioSampleRateHz">
        /// The sample rate in Hz.
        /// </param>
        /// <param name="volume">
        /// The sample value of one channel at its highest level.
        /// </param>
        /// <param name="chipType">
        /// The package, which says what ports there are.
        /// </param>
        public AY38910(uint startPort, string name, float cpuFrequencyHz, int audioSampleRateHz = 44100, float volume = 0.5f, AY38910ChipType chipType = AY38910ChipType.AY38912)
        {
            // Written this way round it also refuses a value that is not a number.
            if (!(cpuFrequencyHz >= 1f)) throw new ArgumentOutOfRangeException(nameof(cpuFrequencyHz));
            if (audioSampleRateHz <= 0) throw new ArgumentOutOfRangeException(nameof(audioSampleRateHz));

            _startPort = startPort;
            Name = name;
            _sampleUnits = (long)Math.Round((double)cpuFrequencyHz);
            _sampleRate = audioSampleRateHz;
            _volume = volume;

            // "The AY-3-8910 has two general purpose 8-bit I/O ports ...; the AY-3-8912 has one port ...; the AY-3-8913
            // has no ports" (data sheet page 5-18).
            _ports = chipType switch
            {
                AY38910ChipType.AY38910 => 2,
                AY38910ChipType.AY38912 => 1,
                _ => 0,
            };

            _coupling = new AY38910Coupling(audioSampleRateHz);
            SoundState.OutputFilter = _coupling;
            Reset();
        }

        /// <summary>
        /// Called with each byte that comes onto the pins of a port: a write to its register while the port is an
        /// output, and the byte in the register when the port becomes one.
        /// </summary>
        public AY38910PortWriteHandler? OnPortWrite { get; set; }

        /// <summary>
        /// Asked for the levels on the pins when a program reads the register of a port.
        /// </summary>
        public AY38910PortReadHandler? OnPortRead { get; set; }

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _startPort + DataToo;

        // "Address bits DA7-DA4 are programmed to recognize only a 0000 code" (GI page 7).
        private bool IsSelected => _latched < AY38910Constants.NumRegisters;

        /// <summary>
        /// The RESET pin: it "will reset all registers to 0" (GI page 13). That turns the three channels off and makes
        /// the ports inputs.
        /// </summary>
        public override void Reset()
        {
            CatchUp();
            Array.Clear(_registers);
            _latched = 0;
            ResetSound();
        }

        /// <summary>
        /// Reads one of the three addresses of the chip.
        /// </summary>
        /// <param name="address">
        /// 0 for the number in the address latch, 1 or 2 for the selected register.
        /// </param>
        /// <returns>
        /// The byte, or $FF where the chip does not drive the bus.
        /// </returns>
        public byte Read(uint address) => address == LatchAddress ? _latched : ReadData(address, true);

        /// <summary>
        /// Shows what a read gives, without asking the part on a port.
        /// </summary>
        /// <param name="address">
        /// 0 for the number in the address latch, 1 or 2 for the selected register.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte Peek(uint address) => address == LatchAddress ? _latched : ReadData(address, false);

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0 || (uint)registerIndex >= AY38910Constants.NumRegisters) return 0;
            return ReadRegister(registerIndex, false);
        }

        /// <summary>
        /// Writes one of the three addresses of the chip. The third is for reading only.
        /// </summary>
        /// <param name="address">
        /// 0 for the address latch, 1 for the selected register.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Write(uint address, byte value)
        {
            // "A latched address will remain valid until the receipt of a new address" (GI page 7).
            if (address == LatchAddress) _latched = value;
            else if (address == Data && IsSelected) WriteRegister(_latched, value);
        }

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port - _startPort <= DataToo;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => Read(port - _startPort);

        /// <inheritdoc/>
        public override byte PeekPort(uint port) => Peek(port - _startPort);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => Write(port - _startPort, value);

        // The bits each register has (GI page 8, Fig. 2).
        private static ReadOnlySpan<byte> RegisterBits =>
        [
            0xFF, 0x0F, 0xFF, 0x0F, 0xFF, 0x0F,     // tone periods, 12 bits each
            0x1F,                                   // noise period
            0xFF,                                   // enable
            0x1F, 0x1F, 0x1F,                       // amplitudes: M and four bits
            0xFF, 0xFF, 0x0F,                       // envelope period and shape
            0xFF, 0xFF,                             // ports
        ];

        private byte ReadData(uint address, bool askPart)
        {
            if (address > DataToo) return NothingDriven;

            // With another number in the latch "the bidirectional buffers are forced to a high impedance state" (GI
            // page 7).
            return IsSelected ? ReadRegister(_latched, askPart) : NothingDriven;
        }

        private byte ReadRegister(int index, bool askPart)
        {
            if (index < PortLatch) return _registers[index];

            // "When in the input mode, the contents of registers R16 and/or R17 will follow the signals applied to the
            // I/O port(s)" (GI page 28; octal for 14 and 15).
            int port = index - PortLatch;
            if (askPart && port < _ports && OnPortRead is { } read) return read((byte)port);
            return IsOutput(port) ? _registers[index] : NothingDriven;
        }

        // Register 7, the truth table of the ports: 1 is output (GI page 21).
        private bool IsOutput(int port) => (_registers[Enable] & (PortAIsOutput << port)) != 0;

        private void WriteRegister(int index, byte value)
        {
            if (index >= PortLatch)
            {
                // The transfer of port data "has no effect at all on sound generation" (GI page 28).
                _registers[index] = value;
                int port = index - PortLatch;
                if (port < _ports && IsOutput(port)) OnPortWrite?.Invoke((byte)port, value);
                return;
            }

            // The sound up to now was made with the old value.
            CatchUp();
            byte before = _registers[index];
            _registers[index] = (byte)(value & RegisterBits[index]);
            SoundRegisterWritten(index);

            // A port that becomes an output puts the byte in its register on the pins.
            if (index == Enable) TurnPorts((byte)(value & ~before));
        }

        private void TurnPorts(byte turnedOn)
        {
            for (int port = 0; port < _ports; port++)
            {
                if ((turnedOn & (PortAIsOutput << port)) != 0) OnPortWrite?.Invoke((byte)port, _registers[PortLatch + port]);
            }
        }
    }
}
