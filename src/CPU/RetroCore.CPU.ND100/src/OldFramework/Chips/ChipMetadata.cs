//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.CPU.ND100.OldFramework.Chips
{

    /// <summary>
    /// Attribute for register definitions - describes memory-mapped registers
    /// </summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
    public class RegisterAttribute : Attribute
    {
        public uint Address { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public RegisterType Type { get; set; }
        public AccessType Access { get; set; }
        public uint ResetValue { get; set; }
        public Type? BitFlagsEnum { get; set; }

        /// <summary>
        /// Define a memory-mapped register for automatic UI generation
        /// </summary>
        /// <param name="address">Register address offset</param>
        /// <param name="name">Register name (e.g., "ICR")</param>
        /// <param name="description">Register description (e.g., "Interrupt Control Register")</param>
        /// <param name="bitFlagsEnum">Optional enum type containing bit field definitions with [BitName] attributes</param>
        public RegisterAttribute(uint address, string name, string description = "", Type? bitFlagsEnum = null)
        {
            Address = address;
            Name = name;
            Description = description;
            Type = RegisterType.Data;
            Access = AccessType.ReadWrite;
            ResetValue = 0;
            BitFlagsEnum = bitFlagsEnum;
        }
    }

    /// <summary>
    /// Attribute for individual register bits - describes bit fields within registers
    /// Use on properties/fields with [Register] attribute for manual bit field definition
    /// </summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = true)]
    public class BitFieldAttribute : Attribute
    {
        public int BitPosition { get; set; }
        public int BitWidth { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public BitFieldType Type { get; set; }

        /// <summary>
        /// Define a bit field within a register for automatic UI generation
        /// </summary>
        /// <param name="bitPosition">Bit position (0-7 for byte registers)</param>
        /// <param name="name">Bit field name (e.g., "TA")</param>
        /// <param name="description">Bit field description (e.g., "Timer A Interrupt")</param>
        /// <param name="bitWidth">Number of bits (default 1)</param>
        public BitFieldAttribute(int bitPosition, string name, string description = "", int bitWidth = 1)
        {
            BitPosition = bitPosition;
            BitWidth = bitWidth;
            Name = name;
            Description = description;
            Type = BitFieldType.Flag;
        }
    }

    /// <summary>
    /// Attribute for enum values representing bit flags - defines display name and description
    /// Use on enum values within [Flags] enums that represent register bit fields
    /// The enum value itself defines the bit position (e.g., 0x0001 = bit 0, 0x0002 = bit 1)
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false)]
    public class BitNameAttribute : Attribute
    {
        public string Name { get; }
        public string Description { get; }

        /// <summary>
        /// Define display name and description for a bit flag enum value
        /// </summary>
        /// <param name="name">Display name for the bit (e.g., "INIT", "Start")</param>
        /// <param name="description">Optional description of the bit's function</param>
        public BitNameAttribute(string name, string description = "")
        {
            Name = name;
            Description = description;
        }
    }

    /// <summary>
    /// Types of registers for categorization in UI
    /// </summary>
    public enum RegisterType
    {
        /// <summary>Data register - holds data values</summary>
        Data,
        /// <summary>Control register - controls chip behavior</summary>
        Control,
        /// <summary>Status register - provides status information</summary>
        Status,
        /// <summary>Address register - holds memory addresses</summary>
        Address,
        /// <summary>Counter register - holds counter values</summary>
        Counter,
        /// <summary>Timer register - timer-related functionality</summary>
        Timer
    }

    /// <summary>
    /// Access types for registers
    /// </summary>
    public enum AccessType
    {
        /// <summary>Read-only register</summary>
        ReadOnly,
        /// <summary>Write-only register</summary>
        WriteOnly,
        /// <summary>Read-write register</summary>
        ReadWrite,
        /// <summary>Read to clear register</summary>
        ReadClear,
        /// <summary>Write to set register</summary>
        WriteSet
    }

    /// <summary>
    /// Types of bit fields
    /// </summary>
    public enum BitFieldType
    {
        /// <summary>Simple flag bit</summary>
        Flag,
        /// <summary>Counter bits</summary>
        Counter,
        /// <summary>Address bits</summary>
        Address,
        /// <summary>Data bits</summary>
        Data,
        /// <summary>Reserved bits</summary>
        Reserved
    }

    /// <summary>
    /// Runtime register information for UI display
    /// </summary>
    public class RegisterInfo
    {
        public uint Address { get; set; }
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public RegisterType Type { get; set; }
        public AccessType Access { get; set; }
        public uint ResetValue { get; set; }
        public List<BitFieldInfo> BitFields { get; set; } = new List<BitFieldInfo>();

        // Runtime values for debugging
        public byte CurrentValue { get; set; }
        public byte PreviousValue { get; set; }
        public bool HasChanged { get; set; }

        /// <summary>
        /// Get current value as binary string for UI display
        /// </summary>
        public string CurrentValueBinary => Convert.ToString(CurrentValue, 2).PadLeft(8, '0');

        /// <summary>
        /// Get current value as decimal string
        /// </summary>
        public string CurrentValueDecimal => CurrentValue.ToString();

        /// <summary>
        /// Get current value as hex string
        /// </summary>
        public string CurrentValueHex => $"${CurrentValue:X2}";
    }

    /// <summary>
    /// Runtime bit field information for UI display
    /// </summary>
    public class BitFieldInfo
    {
        public int BitPosition { get; set; }
        public int BitWidth { get; set; }
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public BitFieldType Type { get; set; }

        // Runtime values for debugging
        public uint CurrentValue { get; set; }
        public uint PreviousValue { get; set; }
        public bool HasChanged { get; set; }

        /// <summary>
        /// Get bit position range for UI display (e.g., "7" or "6-4")
        /// </summary>
        public string BitPositionRange
        {
            get
            {
                if (BitWidth == 1)
                    return BitPosition.ToString();
                else
                    return $"{BitPosition + BitWidth - 1}-{BitPosition}";
            }
        }

        /// <summary>
        /// Get bit mask for this field
        /// </summary>
        public uint BitMask => (1u << BitWidth) - 1 << BitPosition;
    }

    /// <summary>
    /// Complete chip information for UI display
    /// </summary>
    public class ChipInfo
    {
        public string Name { get; set; } = "";
        public string Manufacturer { get; set; } = "";
        public string Description { get; set; } = "";
        public string PartNumber { get; set; } = "";
        public int Year { get; set; }
        public uint BaseAddress { get; set; }
        public uint EndAddress { get; set; }
        public double Frequency { get; set; }
        public int Channels { get; init; }
        public bool HasNoiseGenerator { get; init; }
        public bool HasEnvelopeGenerator { get; init; }


        public List<RegisterInfo> Registers { get; set; } = new List<RegisterInfo>();
        public object? ChipInstance { get; set; }
        public Type? ChipType { get; set; }

        /// <summary>
        /// Get address range as formatted string for UI display
        /// </summary>
        public string AddressRange => $"${BaseAddress:X4}-${EndAddress:X4}";

        /// <summary>
        /// Get frequency as formatted string for UI display
        /// </summary>
        public string FrequencyDisplay
        {
            get
            {
                if (Frequency <= 0) return "N/A";
                if (Frequency >= 1_000_000) return $"{Frequency / 1_000_000:F2} MHz";
                if (Frequency >= 1_000) return $"{Frequency / 1_000:F2} kHz";
                return $"{Frequency:F2} Hz";
            }
        }

        /// <summary>
        /// Get chip info summary for UI display
        /// </summary>
        public string ChipSummary
        {
            get
            {
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(Manufacturer)) parts.Add(Manufacturer);
                if (!string.IsNullOrEmpty(PartNumber)) parts.Add(PartNumber);
                if (Year > 0) parts.Add(Year.ToString());
                return string.Join(" ", parts);
            }
        }
    }
}
