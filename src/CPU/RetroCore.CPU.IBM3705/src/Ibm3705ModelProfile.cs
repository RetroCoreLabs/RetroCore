//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.IBM3705
{
    /// <summary>
    /// What a model with a given storage size is: address width, cycle time and the value
    /// Input X'70' gives.
    /// </summary>
    public sealed class Ibm3705ModelProfile
    {
        /// <summary>Bytes in 1K.</summary>
        private const uint K = 1024;

        private Ibm3705ModelProfile(Ibm3705Model model, uint storageSize, int addressBits, int cycleNanoseconds, ushort storageSizeCode)
        {
            Model = model;
            StorageSize = storageSize;
            AddressBits = addressBits;
            AddressMask = (1u << addressBits) - 1;
            CycleNanoseconds = cycleNanoseconds;
            StorageSizeCode = storageSizeCode;
        }

        /// <summary>Gets the model.</summary>
        public Ibm3705Model Model { get; }

        /// <summary>Gets the installed storage in bytes.</summary>
        public uint StorageSize { get; }

        /// <summary>
        /// Gets the width of an address and of a general register: 16 bits, or with the Extended
        /// Addressing feature 18 (over 64K) or 20 (models J to L) (GC30-3004-6 page 3-1).
        /// </summary>
        public int AddressBits { get; }

        /// <summary>Gets the mask of <see cref="AddressBits"/> bits; addresses wrap at it.</summary>
        public uint AddressMask { get; }

        /// <summary>Gets the length of a machine cycle in nanoseconds (GC30-3004-6 page 4-1).</summary>
        public int CycleNanoseconds { get; }

        /// <summary>Gets what Input X'70' loads (GC30-3004-6 page B-38).</summary>
        public ushort StorageSizeCode { get; }

        /// <summary>Gets a value indicating whether byte X of the registers exists.</summary>
        public bool ExtendedAddressing => AddressBits > 16;

        /// <summary>Gets a value indicating whether the cycle utilization counter register exists (models J to L only).</summary>
        public bool HasCycleUtilizationCounter => Model == Ibm3705Model.Ibm3705IIModelsJToL;

        /// <summary>Make the profile of a model and storage size.</summary>
        /// <param name="model">The model.</param>
        /// <param name="storageSize">Storage in bytes; one of the sizes listed for the model at Input X'70' (GC30-3004-6 page B-38).</param>
        /// <returns>The profile.</returns>
        /// <exception cref="ArgumentOutOfRangeException">When the model was not made with that size.</exception>
        public static Ibm3705ModelProfile Create(Ibm3705Model model, uint storageSize)
        {
            uint k = storageSize / K;
            bool wholeK = storageSize % K == 0;
            switch (model)
            {
                case Ibm3705Model.Ibm3704:
                    if (!wholeK || k < 16 || k > 64 || k % 16 != 0) break;
                    return new Ibm3705ModelProfile(model, storageSize, 16, 600, (ushort)((k / 16) << 12));
                case Ibm3705Model.Ibm3705I:
                    if (!wholeK || k < 16 || k > 240 || k % 32 != 16) break;
                    return new Ibm3705ModelProfile(model, storageSize, k > 64 ? 18 : 16, 1200, (ushort)((k / 16) << 12));
                case Ibm3705Model.Ibm3705IIModelsEToH:
                    if (!wholeK || k < 32 || k > 256 || k % 32 != 0) break;
                    return new Ibm3705ModelProfile(model, storageSize, k > 64 ? 18 : 16, 1000, (ushort)((k / 32) << 9));
                case Ibm3705Model.Ibm3705IIModelsJToL:
                    if (!wholeK || k < 320 || k > 512 || k % 64 != 0) break;

                    // Byte 1 bit 7 marks more than 256K.
                    return new Ibm3705ModelProfile(model, storageSize, 20, 900, (ushort)(((k / 32) << 9) | 1));
                default:
                    break;
            }

            throw new ArgumentOutOfRangeException(nameof(storageSize), storageSize, "IBM made no " + model + " with this much storage (GC30-3004-6 page B-38).");
        }
    }
}
