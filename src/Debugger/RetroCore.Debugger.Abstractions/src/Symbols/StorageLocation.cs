//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// Describes where the runtime value of a symbol lives — a memory
    /// address, a register, or a frame-relative offset. Carried on
    /// <see cref="SymbolEntry.Storage"/> for kinds that have a runtime
    /// location (Parameter / LocalVariable / Register / GlobalVariable /
    /// StaticVariable); kinds without runtime storage use
    /// <see cref="None"/>.
    /// </summary>
    /// <remarks>
    /// 16 bytes packed: 4 (enum) + 4 (int) + 8 (string ref). Lives inline
    /// inside <see cref="SymbolEntry"/> so reading storage info costs one
    /// struct copy, no pointer chase.
    /// </remarks>
    public readonly struct StorageLocation
    {
        /// <summary>Selector for which storage form this location describes.</summary>
        public StorageLocationKind Kind { get; }

        /// <summary>Signed offset. Meaningful for the <c>*Offset</c> kinds; unused (zero) for <see cref="StorageLocationKind.Register"/> and <see cref="StorageLocationKind.Absolute"/> (the address is on <see cref="SymbolEntry.Address"/>). Unit is machine words for <see cref="StorageLocationKind.BRegisterOffset"/> (ND-100/ND-500), bytes for the others.</summary>
        public int Offset { get; }

        /// <summary>Register name (e.g. <c>"R3"</c>, <c>"EAX"</c>, <c>"x5"</c>). Non-null ONLY when <see cref="Kind"/> is <see cref="StorageLocationKind.Register"/>.</summary>
        public string? StorageRegister { get; }

        /// <summary>Construct a storage location. Pick the constructor overload that matches the kind to keep call-site noise low.</summary>
        public StorageLocation(StorageLocationKind kind, int offset, string? storageRegister)
        {
            Kind = kind;
            Offset = offset;
            StorageRegister = storageRegister;
        }

        /// <summary>The "no runtime storage" sentinel — used by Label / SourceFile / scope-marker entries.</summary>
        public static StorageLocation None => default;

        /// <summary>Construct an <see cref="StorageLocationKind.Absolute"/> location — value lives at <see cref="SymbolEntry.Address"/>, no extra offset.</summary>
        public static StorageLocation Absolute() => new StorageLocation(StorageLocationKind.Absolute, 0, null);

        /// <summary>Construct a B-register-relative location (ND-100 / ND-500 stack-frame locals and parameters). <paramref name="offset"/> is in machine words.</summary>
        public static StorageLocation BRegister(int offset) => new StorageLocation(StorageLocationKind.BRegisterOffset, offset, null);

        /// <summary>Construct an SP-relative location. <paramref name="offset"/> is in bytes.</summary>
        public static StorageLocation StackPointer(int offset) => new StorageLocation(StorageLocationKind.StackPointerOffset, offset, null);

        /// <summary>Construct a frame-pointer-relative location. <paramref name="offset"/> is in bytes.</summary>
        public static StorageLocation FramePointer(int offset) => new StorageLocation(StorageLocationKind.FramePointerOffset, offset, null);

        /// <summary>Construct a register location. <paramref name="registerName"/> is the ABI-level name (e.g. <c>"R3"</c>, <c>"x5"</c>).</summary>
        public static StorageLocation InRegister(string registerName) => new StorageLocation(StorageLocationKind.Register, 0, registerName);
    }
}
