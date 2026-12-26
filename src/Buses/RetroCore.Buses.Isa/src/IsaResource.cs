//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// One resource a card claims: a run of ports or memory addresses, an interrupt line or a DMA
    /// channel.
    /// </summary>
    public readonly struct IsaResource
    {
        /// <summary>
        /// Gets the kind of resource.
        /// </summary>
        public readonly IsaResourceKind Kind;

        /// <summary>
        /// Gets the first port or address, or the interrupt line or DMA channel.
        /// </summary>
        public readonly uint First;

        /// <summary>
        /// Gets the last port or address (inclusive); equal to <see cref="First"/> for an
        /// interrupt line or DMA channel.
        /// </summary>
        public readonly uint Last;

        /// <summary>
        /// Builds a resource.
        /// </summary>
        /// <param name="kind">
        /// The kind of resource.
        /// </param>
        /// <param name="first">
        /// The first port or address, or the line or channel.
        /// </param>
        /// <param name="last">
        /// The last port or address (inclusive).
        /// </param>
        public IsaResource(IsaResourceKind kind, uint first, uint last)
        {
            Kind = kind;
            First = first;
            Last = last;
        }

        /// <summary>
        /// Gets whether this resource and another one claim the same thing: the same port, the
        /// same memory address (a memory window and an option ROM both count as memory), the same
        /// interrupt line or the same DMA channel.
        /// </summary>
        /// <param name="other">
        /// The other resource.
        /// </param>
        /// <returns>
        /// True when they overlap.
        /// </returns>
        public bool Overlaps(in IsaResource other)
        {
            if (Space(Kind) != Space(other.Kind))
            {
                return false;
            }
            return First <= other.Last && other.First <= Last;
        }

        /// <summary>
        /// Describes the resource in plain words, for a warning or a list.
        /// </summary>
        /// <returns>
        /// For example <c>I/O ports 3F8h-3FFh</c>, <c>IRQ 4</c> or <c>DMA channel 1</c>.
        /// </returns>
        public string Describe()
        {
            switch (Kind)
            {
                case IsaResourceKind.IoPorts:
                    return First == Last ? "I/O port " + First.ToString("X") + "h" : "I/O ports " + First.ToString("X") + "h-" + Last.ToString("X") + "h";
                case IsaResourceKind.Memory:
                    return "memory " + First.ToString("X5") + "h-" + Last.ToString("X5") + "h";
                case IsaResourceKind.OptionRom:
                    return "option ROM at " + First.ToString("X5") + "h-" + Last.ToString("X5") + "h";
                case IsaResourceKind.Irq:
                    return "IRQ " + First;
                default:
                    return "DMA channel " + First;
            }
        }

        // The address space a kind lives in: memory and option ROMs share one.
        private static int Space(IsaResourceKind kind)
        {
            return kind == IsaResourceKind.OptionRom ? (int)IsaResourceKind.Memory : (int)kind;
        }
    }
}
