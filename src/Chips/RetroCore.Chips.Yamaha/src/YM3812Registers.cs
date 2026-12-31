//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Yamaha
{
    /// <summary>
    /// The registers of the YM3812, by number. The slots leave gaps in the numbers.
    /// </summary>
    /// <remarks>
    /// Yamaha YM3812 application manual; numbers and bits checked against the data sheets of the related Y8950 and
    /// YMF262.
    /// </remarks>
    public enum YM3812Register
    {
        /// <summary>
        /// Test, and waveform select on. Write only; shows the value last written.
        /// </summary>
        [Description("Test, and waveform select on. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812TestBits))]
        Test = 0x01,

        /// <summary>
        /// Timer 1: start value, steps of 80 microseconds. Write only; shows the value last written.
        /// </summary>
        [Description("Timer 1: start value, steps of 80 microseconds. Write only; shows the value last written")]
        Timer1 = 0x02,

        /// <summary>
        /// Timer 2: start value, steps of 320 microseconds. Write only; shows the value last written.
        /// </summary>
        [Description("Timer 2: start value, steps of 320 microseconds. Write only; shows the value last written")]
        Timer2 = 0x03,

        /// <summary>
        /// Timers and interrupts. Write only; shows the value last written.
        /// </summary>
        [Description("Timers and interrupts. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812TimerControlBits))]
        TimerControl = 0x04,

        /// <summary>
        /// Speech mode, and where the keyboard is split. Write only; shows the value last written.
        /// </summary>
        [Description("Speech mode, and where the keyboard is split. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812KeyboardBits))]
        KeyboardSplit = 0x08,

        /// <summary>
        /// Slot 1: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 1: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot1Multiple = 0x20,

        /// <summary>
        /// Slot 2: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 2: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot2Multiple = 0x21,

        /// <summary>
        /// Slot 3: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 3: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot3Multiple = 0x22,

        /// <summary>
        /// Slot 4: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 4: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot4Multiple = 0x23,

        /// <summary>
        /// Slot 5: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 5: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot5Multiple = 0x24,

        /// <summary>
        /// Slot 6: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 6: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot6Multiple = 0x25,

        /// <summary>
        /// Slot 7: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 7: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot7Multiple = 0x28,

        /// <summary>
        /// Slot 8: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 8: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot8Multiple = 0x29,

        /// <summary>
        /// Slot 9: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 9: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot9Multiple = 0x2A,

        /// <summary>
        /// Slot 10: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 10: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot10Multiple = 0x2B,

        /// <summary>
        /// Slot 11: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 11: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot11Multiple = 0x2C,

        /// <summary>
        /// Slot 12: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 12: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot12Multiple = 0x2D,

        /// <summary>
        /// Slot 13: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 13: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot13Multiple = 0x30,

        /// <summary>
        /// Slot 14: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 14: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot14Multiple = 0x31,

        /// <summary>
        /// Slot 15: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 15: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot15Multiple = 0x32,

        /// <summary>
        /// Slot 16: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 16: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot16Multiple = 0x33,

        /// <summary>
        /// Slot 17: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 17: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot17Multiple = 0x34,

        /// <summary>
        /// Slot 18: vibrato, sustain, frequency multiple. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 18: vibrato, sustain, frequency multiple. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812MultipleBits))]
        Slot18Multiple = 0x35,

        /// <summary>
        /// Slot 1: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 1: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot1Level = 0x40,

        /// <summary>
        /// Slot 2: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 2: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot2Level = 0x41,

        /// <summary>
        /// Slot 3: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 3: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot3Level = 0x42,

        /// <summary>
        /// Slot 4: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 4: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot4Level = 0x43,

        /// <summary>
        /// Slot 5: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 5: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot5Level = 0x44,

        /// <summary>
        /// Slot 6: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 6: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot6Level = 0x45,

        /// <summary>
        /// Slot 7: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 7: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot7Level = 0x48,

        /// <summary>
        /// Slot 8: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 8: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot8Level = 0x49,

        /// <summary>
        /// Slot 9: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 9: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot9Level = 0x4A,

        /// <summary>
        /// Slot 10: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 10: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot10Level = 0x4B,

        /// <summary>
        /// Slot 11: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 11: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot11Level = 0x4C,

        /// <summary>
        /// Slot 12: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 12: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot12Level = 0x4D,

        /// <summary>
        /// Slot 13: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 13: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot13Level = 0x50,

        /// <summary>
        /// Slot 14: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 14: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot14Level = 0x51,

        /// <summary>
        /// Slot 15: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 15: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot15Level = 0x52,

        /// <summary>
        /// Slot 16: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 16: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot16Level = 0x53,

        /// <summary>
        /// Slot 17: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 17: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot17Level = 0x54,

        /// <summary>
        /// Slot 18: level. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 18: level. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812LevelBits))]
        Slot18Level = 0x55,

        /// <summary>
        /// Slot 1: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 1: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot1AttackDecay = 0x60,

        /// <summary>
        /// Slot 2: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 2: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot2AttackDecay = 0x61,

        /// <summary>
        /// Slot 3: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 3: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot3AttackDecay = 0x62,

        /// <summary>
        /// Slot 4: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 4: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot4AttackDecay = 0x63,

        /// <summary>
        /// Slot 5: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 5: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot5AttackDecay = 0x64,

        /// <summary>
        /// Slot 6: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 6: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot6AttackDecay = 0x65,

        /// <summary>
        /// Slot 7: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 7: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot7AttackDecay = 0x68,

        /// <summary>
        /// Slot 8: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 8: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot8AttackDecay = 0x69,

        /// <summary>
        /// Slot 9: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 9: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot9AttackDecay = 0x6A,

        /// <summary>
        /// Slot 10: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 10: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot10AttackDecay = 0x6B,

        /// <summary>
        /// Slot 11: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 11: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot11AttackDecay = 0x6C,

        /// <summary>
        /// Slot 12: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 12: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot12AttackDecay = 0x6D,

        /// <summary>
        /// Slot 13: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 13: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot13AttackDecay = 0x70,

        /// <summary>
        /// Slot 14: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 14: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot14AttackDecay = 0x71,

        /// <summary>
        /// Slot 15: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 15: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot15AttackDecay = 0x72,

        /// <summary>
        /// Slot 16: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 16: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot16AttackDecay = 0x73,

        /// <summary>
        /// Slot 17: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 17: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot17AttackDecay = 0x74,

        /// <summary>
        /// Slot 18: attack and decay rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 18: attack and decay rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812AttackDecayBits))]
        Slot18AttackDecay = 0x75,

        /// <summary>
        /// Slot 1: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 1: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot1SustainRelease = 0x80,

        /// <summary>
        /// Slot 2: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 2: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot2SustainRelease = 0x81,

        /// <summary>
        /// Slot 3: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 3: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot3SustainRelease = 0x82,

        /// <summary>
        /// Slot 4: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 4: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot4SustainRelease = 0x83,

        /// <summary>
        /// Slot 5: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 5: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot5SustainRelease = 0x84,

        /// <summary>
        /// Slot 6: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 6: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot6SustainRelease = 0x85,

        /// <summary>
        /// Slot 7: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 7: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot7SustainRelease = 0x88,

        /// <summary>
        /// Slot 8: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 8: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot8SustainRelease = 0x89,

        /// <summary>
        /// Slot 9: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 9: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot9SustainRelease = 0x8A,

        /// <summary>
        /// Slot 10: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 10: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot10SustainRelease = 0x8B,

        /// <summary>
        /// Slot 11: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 11: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot11SustainRelease = 0x8C,

        /// <summary>
        /// Slot 12: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 12: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot12SustainRelease = 0x8D,

        /// <summary>
        /// Slot 13: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 13: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot13SustainRelease = 0x90,

        /// <summary>
        /// Slot 14: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 14: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot14SustainRelease = 0x91,

        /// <summary>
        /// Slot 15: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 15: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot15SustainRelease = 0x92,

        /// <summary>
        /// Slot 16: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 16: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot16SustainRelease = 0x93,

        /// <summary>
        /// Slot 17: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 17: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot17SustainRelease = 0x94,

        /// <summary>
        /// Slot 18: sustain level and release rate. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 18: sustain level and release rate. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812SustainReleaseBits))]
        Slot18SustainRelease = 0x95,

        /// <summary>
        /// Channel 1: frequency number, low byte. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 1: frequency number, low byte. Write only; shows the value last written")]
        Channel1FrequencyLow = 0xA0,

        /// <summary>
        /// Channel 2: frequency number, low byte. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 2: frequency number, low byte. Write only; shows the value last written")]
        Channel2FrequencyLow = 0xA1,

        /// <summary>
        /// Channel 3: frequency number, low byte. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 3: frequency number, low byte. Write only; shows the value last written")]
        Channel3FrequencyLow = 0xA2,

        /// <summary>
        /// Channel 4: frequency number, low byte. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 4: frequency number, low byte. Write only; shows the value last written")]
        Channel4FrequencyLow = 0xA3,

        /// <summary>
        /// Channel 5: frequency number, low byte. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 5: frequency number, low byte. Write only; shows the value last written")]
        Channel5FrequencyLow = 0xA4,

        /// <summary>
        /// Channel 6: frequency number, low byte. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 6: frequency number, low byte. Write only; shows the value last written")]
        Channel6FrequencyLow = 0xA5,

        /// <summary>
        /// Channel 7: frequency number, low byte. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 7: frequency number, low byte. Write only; shows the value last written")]
        Channel7FrequencyLow = 0xA6,

        /// <summary>
        /// Channel 8: frequency number, low byte. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 8: frequency number, low byte. Write only; shows the value last written")]
        Channel8FrequencyLow = 0xA7,

        /// <summary>
        /// Channel 9: frequency number, low byte. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 9: frequency number, low byte. Write only; shows the value last written")]
        Channel9FrequencyLow = 0xA8,

        /// <summary>
        /// Channel 1: key on, octave, frequency number high bits. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 1: key on, octave, frequency number high bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812KeyOnBits))]
        Channel1KeyOn = 0xB0,

        /// <summary>
        /// Channel 2: key on, octave, frequency number high bits. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 2: key on, octave, frequency number high bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812KeyOnBits))]
        Channel2KeyOn = 0xB1,

        /// <summary>
        /// Channel 3: key on, octave, frequency number high bits. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 3: key on, octave, frequency number high bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812KeyOnBits))]
        Channel3KeyOn = 0xB2,

        /// <summary>
        /// Channel 4: key on, octave, frequency number high bits. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 4: key on, octave, frequency number high bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812KeyOnBits))]
        Channel4KeyOn = 0xB3,

        /// <summary>
        /// Channel 5: key on, octave, frequency number high bits. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 5: key on, octave, frequency number high bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812KeyOnBits))]
        Channel5KeyOn = 0xB4,

        /// <summary>
        /// Channel 6: key on, octave, frequency number high bits. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 6: key on, octave, frequency number high bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812KeyOnBits))]
        Channel6KeyOn = 0xB5,

        /// <summary>
        /// Channel 7: key on, octave, frequency number high bits. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 7: key on, octave, frequency number high bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812KeyOnBits))]
        Channel7KeyOn = 0xB6,

        /// <summary>
        /// Channel 8: key on, octave, frequency number high bits. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 8: key on, octave, frequency number high bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812KeyOnBits))]
        Channel8KeyOn = 0xB7,

        /// <summary>
        /// Channel 9: key on, octave, frequency number high bits. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 9: key on, octave, frequency number high bits. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812KeyOnBits))]
        Channel9KeyOn = 0xB8,

        /// <summary>
        /// Depth of tremolo and vibrato, and the drums. Write only; shows the value last written.
        /// </summary>
        [Description("Depth of tremolo and vibrato, and the drums. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812RhythmBits))]
        Rhythm = 0xBD,

        /// <summary>
        /// Channel 1: feedback, and how the two slots are joined. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 1: feedback, and how the two slots are joined. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812FeedbackBits))]
        Channel1Feedback = 0xC0,

        /// <summary>
        /// Channel 2: feedback, and how the two slots are joined. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 2: feedback, and how the two slots are joined. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812FeedbackBits))]
        Channel2Feedback = 0xC1,

        /// <summary>
        /// Channel 3: feedback, and how the two slots are joined. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 3: feedback, and how the two slots are joined. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812FeedbackBits))]
        Channel3Feedback = 0xC2,

        /// <summary>
        /// Channel 4: feedback, and how the two slots are joined. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 4: feedback, and how the two slots are joined. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812FeedbackBits))]
        Channel4Feedback = 0xC3,

        /// <summary>
        /// Channel 5: feedback, and how the two slots are joined. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 5: feedback, and how the two slots are joined. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812FeedbackBits))]
        Channel5Feedback = 0xC4,

        /// <summary>
        /// Channel 6: feedback, and how the two slots are joined. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 6: feedback, and how the two slots are joined. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812FeedbackBits))]
        Channel6Feedback = 0xC5,

        /// <summary>
        /// Channel 7: feedback, and how the two slots are joined. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 7: feedback, and how the two slots are joined. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812FeedbackBits))]
        Channel7Feedback = 0xC6,

        /// <summary>
        /// Channel 8: feedback, and how the two slots are joined. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 8: feedback, and how the two slots are joined. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812FeedbackBits))]
        Channel8Feedback = 0xC7,

        /// <summary>
        /// Channel 9: feedback, and how the two slots are joined. Write only; shows the value last written.
        /// </summary>
        [Description("Channel 9: feedback, and how the two slots are joined. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812FeedbackBits))]
        Channel9Feedback = 0xC8,

        /// <summary>
        /// Slot 1: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 1: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot1Waveform = 0xE0,

        /// <summary>
        /// Slot 2: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 2: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot2Waveform = 0xE1,

        /// <summary>
        /// Slot 3: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 3: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot3Waveform = 0xE2,

        /// <summary>
        /// Slot 4: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 4: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot4Waveform = 0xE3,

        /// <summary>
        /// Slot 5: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 5: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot5Waveform = 0xE4,

        /// <summary>
        /// Slot 6: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 6: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot6Waveform = 0xE5,

        /// <summary>
        /// Slot 7: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 7: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot7Waveform = 0xE8,

        /// <summary>
        /// Slot 8: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 8: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot8Waveform = 0xE9,

        /// <summary>
        /// Slot 9: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 9: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot9Waveform = 0xEA,

        /// <summary>
        /// Slot 10: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 10: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot10Waveform = 0xEB,

        /// <summary>
        /// Slot 11: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 11: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot11Waveform = 0xEC,

        /// <summary>
        /// Slot 12: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 12: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot12Waveform = 0xED,

        /// <summary>
        /// Slot 13: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 13: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot13Waveform = 0xF0,

        /// <summary>
        /// Slot 14: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 14: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot14Waveform = 0xF1,

        /// <summary>
        /// Slot 15: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 15: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot15Waveform = 0xF2,

        /// <summary>
        /// Slot 16: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 16: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot16Waveform = 0xF3,

        /// <summary>
        /// Slot 17: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 17: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot17Waveform = 0xF4,

        /// <summary>
        /// Slot 18: waveform. Write only; shows the value last written.
        /// </summary>
        [Description("Slot 18: waveform. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(YM3812WaveformBits))]
        Slot18Waveform = 0xF5,
    }

    /// <summary>
    /// Register $01.
    /// </summary>
    [Flags]
    public enum YM3812TestBits : byte
    {
        /// <summary>
        /// The waveform registers work.
        /// </summary>
        [Description("The waveform registers work")]
        WaveformSelect = 1 << 5,
    }

    /// <summary>
    /// Register $04.
    /// </summary>
    [Flags]
    public enum YM3812TimerControlBits : byte
    {
        /// <summary>
        /// Timer 1 runs.
        /// </summary>
        [Description("Timer 1 runs")]
        Start1 = 1 << 0,

        /// <summary>
        /// Timer 2 runs.
        /// </summary>
        [Description("Timer 2 runs")]
        Start2 = 1 << 1,

        /// <summary>
        /// Timer 2 does not set its flag.
        /// </summary>
        [Description("Timer 2 does not set its flag")]
        Mask2 = 1 << 5,

        /// <summary>
        /// Timer 1 does not set its flag.
        /// </summary>
        [Description("Timer 1 does not set its flag")]
        Mask1 = 1 << 6,

        /// <summary>
        /// Written 1: clears the flags.
        /// </summary>
        [Description("Written 1: clears the flags")]
        Reset = 1 << 7,
    }

    /// <summary>
    /// Register $08.
    /// </summary>
    [Flags]
    public enum YM3812KeyboardBits : byte
    {
        /// <summary>
        /// Which bit of the frequency number splits the keyboard.
        /// </summary>
        [Description("Which bit of the frequency number splits the keyboard")]
        NoteSelect = 1 << 6,

        /// <summary>
        /// Speech synthesis mode.
        /// </summary>
        [Description("Speech synthesis mode")]
        SpeechMode = 1 << 7,
    }

    /// <summary>
    /// Registers $20 to $35.
    /// </summary>
    [Flags]
    public enum YM3812MultipleBits : byte
    {
        /// <summary>
        /// Frequency multiple.
        /// </summary>
        [Description("Frequency multiple")]
        Multiple = 0x0F,

        /// <summary>
        /// The envelope is faster for higher notes.
        /// </summary>
        [Description("The envelope is faster for higher notes")]
        KeyScaleRate = 1 << 4,

        /// <summary>
        /// The sustain level is held while the key is on.
        /// </summary>
        [Description("The sustain level is held while the key is on")]
        Sustained = 1 << 5,

        /// <summary>
        /// Vibrato.
        /// </summary>
        [Description("Vibrato")]
        Vibrato = 1 << 6,

        /// <summary>
        /// Tremolo.
        /// </summary>
        [Description("Tremolo")]
        Tremolo = 1 << 7,
    }

    /// <summary>
    /// Registers $40 to $55.
    /// </summary>
    [Flags]
    public enum YM3812LevelBits : byte
    {
        /// <summary>
        /// How much it is turned down, steps of 0.75 dB.
        /// </summary>
        [Description("How much it is turned down, steps of 0.75 dB")]
        TotalLevel = 0x3F,

        /// <summary>
        /// Higher notes are turned down more.
        /// </summary>
        [Description("Higher notes are turned down more")]
        KeyScaleLevel = 0xC0,
    }

    /// <summary>
    /// Registers $60 to $75.
    /// </summary>
    [Flags]
    public enum YM3812AttackDecayBits : byte
    {
        /// <summary>
        /// Decay rate.
        /// </summary>
        [Description("Decay rate")]
        Decay = 0x0F,

        /// <summary>
        /// Attack rate.
        /// </summary>
        [Description("Attack rate")]
        Attack = 0xF0,
    }

    /// <summary>
    /// Registers $80 to $95.
    /// </summary>
    [Flags]
    public enum YM3812SustainReleaseBits : byte
    {
        /// <summary>
        /// Release rate.
        /// </summary>
        [Description("Release rate")]
        Release = 0x0F,

        /// <summary>
        /// Sustain level: 0 = loudest.
        /// </summary>
        [Description("Sustain level: 0 = loudest")]
        Sustain = 0xF0,
    }

    /// <summary>
    /// Registers $B0 to $B8.
    /// </summary>
    [Flags]
    public enum YM3812KeyOnBits : byte
    {
        /// <summary>
        /// Frequency number, bits 9 and 8.
        /// </summary>
        [Description("Frequency number, bits 9 and 8")]
        FrequencyHigh = 0x03,

        /// <summary>
        /// Octave.
        /// </summary>
        [Description("Octave")]
        Block = 0x1C,

        /// <summary>
        /// The note sounds.
        /// </summary>
        [Description("The note sounds")]
        KeyOn = 1 << 5,
    }

    /// <summary>
    /// Register $BD.
    /// </summary>
    [Flags]
    public enum YM3812RhythmBits : byte
    {
        /// <summary>
        /// Hi-hat.
        /// </summary>
        [Description("Hi-hat")]
        HighHat = 1 << 0,

        /// <summary>
        /// Cymbal.
        /// </summary>
        [Description("Cymbal")]
        Cymbal = 1 << 1,

        /// <summary>
        /// Tom-tom.
        /// </summary>
        [Description("Tom-tom")]
        TomTom = 1 << 2,

        /// <summary>
        /// Snare drum.
        /// </summary>
        [Description("Snare drum")]
        SnareDrum = 1 << 3,

        /// <summary>
        /// Bass drum.
        /// </summary>
        [Description("Bass drum")]
        BassDrum = 1 << 4,

        /// <summary>
        /// Channels 7 to 9 are drums.
        /// </summary>
        [Description("Channels 7 to 9 are drums")]
        Rhythm = 1 << 5,

        /// <summary>
        /// Deep vibrato.
        /// </summary>
        [Description("Deep vibrato")]
        VibratoDepth = 1 << 6,

        /// <summary>
        /// Deep tremolo.
        /// </summary>
        [Description("Deep tremolo")]
        TremoloDepth = 1 << 7,
    }

    /// <summary>
    /// Registers $C0 to $C8.
    /// </summary>
    [Flags]
    public enum YM3812FeedbackBits : byte
    {
        /// <summary>
        /// 1 = both slots are heard, 0 = the first one modulates the second.
        /// </summary>
        [Description("1 = both slots are heard, 0 = the first one modulates the second")]
        Additive = 1 << 0,

        /// <summary>
        /// How much slot 1 modulates itself.
        /// </summary>
        [Description("How much slot 1 modulates itself")]
        Feedback = 0x0E,
    }

    /// <summary>
    /// Registers $E0 to $F5.
    /// </summary>
    [Flags]
    public enum YM3812WaveformBits : byte
    {
        /// <summary>
        /// 0 sine, 1 half sine, 2 sine with both halves up, 3 quarter pulses.
        /// </summary>
        [Description("0 sine, 1 half sine, 2 sine with both halves up, 3 quarter pulses")]
        Waveform = 0x03,
    }
}
