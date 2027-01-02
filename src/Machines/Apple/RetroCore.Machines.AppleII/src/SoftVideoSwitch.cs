//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The plug the monitor is on. With a Videoterm in the machine it is the Soft Video Switch of Videx, which gives one
    /// monitor the picture of the computer or of the card; without one it is the computer's own.
    /// </summary>
    /// <remarks>
    /// Source: "Videoterm Installation and Operation Manual", page 6-6. While the computer shows graphics the switch
    /// gives its picture. In text mode annunciator 0 decides: off for the computer, on for the card.
    /// The manual gives <c>$C058</c> as "on", but the ROM of the card refers to <c>$C059</c> to show its picture.
    /// </remarks>
    // The plug of the computer, or the switch of the card when one is fitted: no maker, part number or year is stated.
    // The Soft Video Switch, the colour killer and annunciator 0: Videoterm Installation and Operation Manual (Videx), "Soft
    // Video Switch Theory of Operation", pages 6-5 and 6-6.
    [Chip(0,
        Name = "Monitor plug (Soft Video Switch)",
        Description = "Gives the monitor the picture of the computer or of the Videoterm card: the Soft Video Switch of Videx when the card is fitted, else the computer's own picture.")]
    public sealed class SoftVideoSwitch : IDisplayChip
    {
        private readonly AppleIIDisplay _computer;
        private readonly AppleIISoftSwitches _switches;
        private bool _wasCard;

        /// <summary>Makes the switch.</summary>
        /// <param name="computer">The picture of the computer.</param>
        /// <param name="switches">The switches of the computer, for the annunciator and the text mode.</param>
        internal SoftVideoSwitch(AppleIIDisplay computer, AppleIISoftSwitches switches)
        {
            _computer = computer;
            _switches = switches;
        }

        /// <summary>The Videoterm, or null.</summary>
        public VideotermCard? Card { get; internal set; }

        /// <summary>Whether the monitor shows the picture of the card.</summary>
        public bool ShowsCard => Card != null && _switches.An0 && _switches.TextMode;

        private IDisplayChip Source => ShowsCard ? Card! : _computer;

        /// <inheritdoc/>
        public string Name => Source.Name;

        /// <inheritdoc/>
        public string ChipType => Source.ChipType;

        /// <inheritdoc/>
        public bool IsEnabled
        {
            get => Source.IsEnabled;
            set => Source.IsEnabled = value;
        }

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => Source.Capabilities;

        /// <summary>Whether there is a new picture. The other source is always a new one.</summary>
        public bool HasNewFrame
        {
            get
            {
                bool isCard = ShowsCard;
                bool changed = isCard != _wasCard;
                _wasCard = isCard;
                return Source.HasNewFrame || changed;
            }
        }

        /// <inheritdoc/>
        public uint[]? GetDisplayBuffer() => Source.GetDisplayBuffer();

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics() => Source.GetDisplayStatistics();

        /// <inheritdoc/>
        public void SetActive(bool active) => Source.SetActive(active);

        /// <summary>The switch has no reset; the parts behind it have their own.</summary>
        public void Reset()
        {
        }
    }
}
