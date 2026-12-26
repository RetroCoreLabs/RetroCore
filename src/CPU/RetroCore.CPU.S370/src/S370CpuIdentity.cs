//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// What STORE CPU ID (STIDP) reports: the identity of one CPU. Set by the machine; the CPU
    /// only stores it.
    /// </summary>
    /// <remarks>
    /// <para>Layout of the doubleword STIDP stores (GA22-7000-4 "Store CPU ID", page 111):
    /// bits 0-7 version code, bits 8-31 CPU identification number (six digits taken from the
    /// serial number), bits 32-47 model number (four digits, a zero then the three-digit model,
    /// for example 0158), bits 48-63 the length in bytes of the longest machine-check extended
    /// logout the CPU can store.</para>
    /// <para>The digits are stored as the hexadecimal digits of the fields, so serial number
    /// 012345 is <c>0x012345</c> and model 0158 is <c>0x0158</c>.</para>
    /// <para>The CPU starts with <see cref="Generic"/>, which names no real IBM model. A machine
    /// that is a real model sets its own identity (for example a 370/158) through
    /// <see cref="S370Cpu.Identity"/>.</para>
    /// </remarks>
    public readonly struct S370CpuIdentity
    {
        /// <summary>
        /// Build an identity.
        /// </summary>
        /// <param name="versionCode">Bits 0-7: model-dependent version code.</param>
        /// <param name="identificationNumber">Bits 8-31: six serial-number digits, as hex digits.</param>
        /// <param name="modelNumber">Bits 32-47: four model-number digits, as hex digits.</param>
        /// <param name="maximumMcelLength">Bits 48-63: longest machine-check extended logout, in bytes.</param>
        public S370CpuIdentity(byte versionCode, uint identificationNumber, ushort modelNumber, ushort maximumMcelLength)
        {
            VersionCode = versionCode;
            IdentificationNumber = identificationNumber & 0x00FFFFFFu;
            ModelNumber = modelNumber;
            MaximumMcelLength = maximumMcelLength;
        }

        /// <summary>
        /// The identity of the generic machines: all fields zero. Model 0000 is not a real IBM
        /// model, so a program that tests the model number sees that this is not one. No machine
        /// check extended logout exists on this CPU, so its length is 0.
        /// </summary>
        public static S370CpuIdentity Generic => ForModel(S370CpuModelNumber.Generic);

        /// <summary>
        /// The identity of a known model: the model number from <paramref name="model"/>, the
        /// serial-number digits given, and version code and logout length zero.
        /// </summary>
        /// <param name="model">The model.</param>
        /// <param name="identificationNumber">Six serial-number digits as hex digits; 0 when not given.</param>
        /// <returns>The identity.</returns>
        /// <remarks>
        /// The version code and the logout length are model-dependent and are not in the
        /// Principles of Operation; this helper sets them to zero. To set them, use the
        /// constructor, which takes every field.
        /// </remarks>
        public static S370CpuIdentity ForModel(S370CpuModelNumber model, uint identificationNumber = 0) =>
            new S370CpuIdentity(0, identificationNumber, (ushort)model, 0);

        /// <summary>Gets the version code (bits 0-7).</summary>
        public byte VersionCode { get; }

        /// <summary>Gets the CPU identification number (bits 8-31).</summary>
        public uint IdentificationNumber { get; }

        /// <summary>Gets the model number (bits 32-47).</summary>
        public ushort ModelNumber { get; }

        /// <summary>Gets the longest machine-check extended logout in bytes (bits 48-63).</summary>
        public ushort MaximumMcelLength { get; }

        /// <summary>
        /// The doubleword STIDP stores.
        /// </summary>
        /// <returns>Bits 0-63 as one value.</returns>
        public ulong ToDoubleword() =>
            ((ulong)VersionCode << 56) | ((ulong)IdentificationNumber << 32) | ((ulong)ModelNumber << 16) | MaximumMcelLength;
    }
}
