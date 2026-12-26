//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Storage;
using RetroCore.Abstractions.Text;
using RetroCore.Machines.Base.Activity;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// A fixed row of device-activity LEDs — drive lamps and serial TX/RX — driven by the machine's
    /// <see cref="DeviceActivityHub"/>, grouped into sections (HDD / floppy / tape / per serial port)
    /// separated by a vertical divider.
    /// </summary>
    /// <remarks>
    /// <para>The row is built from the hub snapshot: one LED per registered indicator, in registration
    /// order, bucketed by <see cref="DeviceActivitySample.Group"/> and ordered by category
    /// (HDD → Floppy → Tape → Serial → Network → Other). A 2px divider is drawn between non-empty
    /// groups, so a two-serial-port machine shows <c>… | ▲COM1 ▼COM1 | ▲COM2 ▼COM2</c>.</para>
    ///
    /// <para>Each LED is a pure activity light: <b>dark when idle</b>, lit while active — green for
    /// storage / serial RX, amber for serial TX — fading for momentary pulses and held steady for a
    /// motor-on level lamp (the hub pins its level). For storage bays the <b>label</b> carries the
    /// mounted/empty cue (bright when media is in, dim when empty) via
    /// <see cref="IStorageMountable.IsMounted"/>, with the mounted image shown on hover.</para>
    /// </remarks>
    public sealed class DeviceActivityLedBar : StackPanel
    {
        /// <summary>Lit colour for storage activity / serial receive.</summary>
        private static readonly Color GreenColor = Color.FromRgb(0x33, 0xFF, 0x66);

        /// <summary>Lit colour for serial transmit.</summary>
        private static readonly Color AmberColor = Color.FromRgb(0xFF, 0xB0, 0x33);

        /// <summary>Idle (unlit) LED colour — a dark dot.</summary>
        // Unlit LED, deliberately not themed - it models a dark indicator, not a chrome surface.
        private static readonly IBrush IdleBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3D));

        /// <summary>Label colour for a mounted storage bay / an active (non-storage) indicator.</summary>
        private static IBrush LabelBrush => Themes.ThemeBrushes.PrimaryText;

        /// <summary>Label colour for an empty storage bay (dimmed).</summary>
        private static IBrush LabelDimBrush => Themes.ThemeBrushes.DisabledText;

        /// <summary>Colour of the 2px vertical group divider.</summary>
        private static IBrush DividerBrush => Themes.ThemeBrushes.Border;

        /// <summary>Below this level an indicator is treated as idle.</summary>
        private const float ActiveThreshold = 0.02f;

        /// <summary>Reused snapshot buffer so the per-tick update allocates nothing.</summary>
        private readonly List<DeviceActivitySample> _scratch = new List<DeviceActivitySample>();

        /// <summary>The LED rows currently displayed, keyed by indicator id.</summary>
        private readonly Dictionary<string, LedRow> _leds = new Dictionary<string, LedRow>();

        /// <summary>Signature of the currently built row (ids + groups), so we rebuild only on a structural change.</summary>
        private string _structure = string.Empty;

        /// <summary>The current machine's storage surface, for the mounted/empty label cue + tooltip. Null when none.</summary>
        private IStorageMountable? _mountable;

        /// <summary>
        /// Initializes a horizontal LED bar.
        /// </summary>
        public DeviceActivityLedBar()
        {
            Orientation = Orientation.Horizontal;
            Spacing = 8;
            VerticalAlignment = VerticalAlignment.Center;
        }

        /// <summary>
        /// Sets the storage surface used for the mounted/empty label cue and hover tooltip.
        /// </summary>
        /// <remarks>
        /// Call on every boot / machine switch. The LED set itself comes from the hub on
        /// <see cref="Update"/>; this only supplies the storage mount state.
        /// </remarks>
        /// <param name="mountable">The attached machine's storage surface, or <c>null</c>.</param>
        public void SetMachine(IStorageMountable? mountable)
        {
            _mountable = mountable;
        }

        /// <summary>
        /// Decays and reads the hub, (re)builds the grouped row when its structure changes, then
        /// repaints every LED for its current activity + (storage) mount state.
        /// </summary>
        /// <param name="hub">The current machine's device-activity hub, or <c>null</c> when none.</param>
        public void Update(DeviceActivityHub? hub)
        {
            if (hub == null)
            {
                if (_leds.Count != 0)
                {
                    Children.Clear();
                    _leds.Clear();
                    _structure = string.Empty;
                }

                return;
            }

            hub.Decay();
            hub.Snapshot(_scratch);

            string signature = BuildSignature(_scratch);
            if (signature != _structure)
            {
                Rebuild(_scratch);
                _structure = signature;
            }

            for (int i = 0; i < _scratch.Count; i++)
            {
                DeviceActivitySample sample = _scratch[i];
                if (_leds.TryGetValue(sample.Id, out LedRow? row) && row != null)
                {
                    Paint(row, sample);
                }
            }
        }

        /// <summary>
        /// Builds a stable signature of the snapshot's structure (ids + groups) so the row is rebuilt
        /// only when the set of indicators changes (machine switch), not every tick.
        /// </summary>
        /// <param name="samples">The current snapshot.</param>
        /// <returns>A signature string.</returns>
        private static string BuildSignature(List<DeviceActivitySample> samples)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(samples.Count * 12);
            for (int i = 0; i < samples.Count; i++)
            {
                sb.Append(samples[i].Id).Append('|');
            }

            return sb.ToString();
        }

        /// <summary>
        /// Rebuilds the grouped LED row from the snapshot: groups ordered by category, a 2px divider
        /// between non-empty groups, LEDs within a group in registration order.
        /// </summary>
        /// <param name="samples">The current snapshot.</param>
        private void Rebuild(List<DeviceActivitySample> samples)
        {
            Children.Clear();
            _leds.Clear();

            // Collect groups in first-appearance order, with the category of their first member.
            List<string> groupOrder = new List<string>();
            Dictionary<string, DeviceActivityCategory> groupCategory = new Dictionary<string, DeviceActivityCategory>();
            Dictionary<string, int> groupFirst = new Dictionary<string, int>();
            for (int i = 0; i < samples.Count; i++)
            {
                string g = samples[i].Group;
                if (!groupCategory.ContainsKey(g))
                {
                    groupCategory.Add(g, samples[i].Category);
                    groupFirst.Add(g, i);
                    groupOrder.Add(g);
                }
            }

            // Order groups by (category rank, first appearance) — stable insertion sort (small N, no LINQ).
            for (int a = 1; a < groupOrder.Count; a++)
            {
                string key = groupOrder[a];
                int rank = CategoryRank(groupCategory[key]);
                int first = groupFirst[key];
                int b = a - 1;
                while (b >= 0 && IsAfter(groupOrder[b], groupCategory, groupFirst, rank, first))
                {
                    groupOrder[b + 1] = groupOrder[b];
                    b--;
                }

                groupOrder[b + 1] = key;
            }

            // Emit each non-empty group, with a divider before every group except the first.
            bool firstGroup = true;
            for (int gi = 0; gi < groupOrder.Count; gi++)
            {
                string group = groupOrder[gi];
                if (!firstGroup)
                {
                    Children.Add(CreateDivider());
                }

                firstGroup = false;

                for (int i = 0; i < samples.Count; i++)
                {
                    DeviceActivitySample sample = samples[i];
                    if (sample.Group != group)
                    {
                        continue;
                    }

                    LedRow row = CreateLed(sample);
                    _leds[sample.Id] = row;
                    Children.Add(row.Container);
                }
            }
        }

        /// <summary>
        /// Returns whether group at <paramref name="b"/> sorts after the (rank, first) key — the
        /// insertion-sort comparator, ordering by category rank then first-appearance index.
        /// </summary>
        private static bool IsAfter(string bKey, Dictionary<string, DeviceActivityCategory> cat, Dictionary<string, int> firstIndex, int rank, int first)
        {
            int bRank = CategoryRank(cat[bKey]);
            if (bRank != rank)
            {
                return bRank > rank;
            }

            return firstIndex[bKey] > first;
        }

        /// <summary>
        /// Fixed left-to-right category ordering: HDD → Floppy → Tape → Serial → Network → Other.
        /// </summary>
        /// <param name="category">The indicator category.</param>
        /// <returns>A sort rank (lower = further left).</returns>
        private static int CategoryRank(DeviceActivityCategory category)
        {
            switch (category)
            {
                case DeviceActivityCategory.HardDisk: return 0;
                case DeviceActivityCategory.Floppy: return 1;
                case DeviceActivityCategory.Tape: return 2;
                case DeviceActivityCategory.SerialTransmit: return 3;
                case DeviceActivityCategory.SerialReceive: return 3;
                case DeviceActivityCategory.Network: return 4;
                default: return 5;
            }
        }

        /// <summary>
        /// Repaints a single LED for its activity (dark/lit) and, for storage bays, its mounted label
        /// cue + tooltip.
        /// </summary>
        /// <param name="row">The LED row.</param>
        /// <param name="sample">Its current snapshot state.</param>
        private void Paint(LedRow row, DeviceActivitySample sample)
        {
            if (sample.Level > ActiveThreshold)
            {
                Color lit = LitColor(sample.Category);
                row.Dot.Background = new SolidColorBrush(lit, sample.Level);
            }
            else
            {
                row.Dot.Background = IdleBrush;
            }

            // Storage bays carry a mounted/empty cue on the label; non-storage indicators stay normal.
            if (IsStorage(sample.Category))
            {
                bool mounted = _mountable != null && SafeIsMounted(sample.Id);
                if (row.Mounted != mounted || row.TooltipText == null)
                {
                    row.Mounted = mounted;
                    row.Text.Foreground = mounted ? LabelBrush : LabelDimBrush;
                    RefreshTooltip(row, sample.Label, mounted);
                }
            }
        }

        /// <summary>Lit colour for a category — green for storage / RX, amber for TX.</summary>
        private static Color LitColor(DeviceActivityCategory category)
        {
            return category == DeviceActivityCategory.SerialTransmit ? AmberColor : GreenColor;
        }

        /// <summary>Whether a category is a storage bay (gets the mounted/empty label cue).</summary>
        private static bool IsStorage(DeviceActivityCategory category)
        {
            return category == DeviceActivityCategory.HardDisk
                || category == DeviceActivityCategory.Floppy
                || category == DeviceActivityCategory.Tape;
        }

        /// <summary>
        /// Sets the LED's hover tooltip from the mounted media info (storage bays only).
        /// </summary>
        private void RefreshTooltip(LedRow row, string label, bool mounted)
        {
            string tip;
            if (!mounted || _mountable == null)
            {
                tip = label + " — empty";
            }
            else
            {
                MountedMediaInfo? info = SafeGetMountInfo(row.Id);
                if (info.HasValue)
                {
                    MountedMediaInfo m = info.Value;
                    string size = m.SizeBytes >= 0 ? ByteSizeFormatter.Format(m.SizeBytes) : "unknown size";
                    string mode = m.IsReadOnly ? "read-only" : "read/write";
                    tip = label + "\n" + m.Name + "\n" + size + " · " + mode;
                }
                else
                {
                    tip = label + " — mounted";
                }
            }

            row.TooltipText = tip;
            ToolTip.SetTip(row.Container, tip);
        }

        /// <summary>Parses an indicator id <c>slotId:unit</c> and queries mounted state, swallowing machine faults.</summary>
        private bool SafeIsMounted(string id)
        {
            if (!TrySplitId(id, out string slotId, out int unit))
            {
                return false;
            }

            try
            {
                return _mountable!.IsMounted(slotId, unit);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Parses an indicator id and queries mounted media info, swallowing machine faults.</summary>
        private MountedMediaInfo? SafeGetMountInfo(string id)
        {
            if (!TrySplitId(id, out string slotId, out int unit))
            {
                return null;
            }

            try
            {
                return _mountable!.GetMountInfo(slotId, unit);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Splits an indicator id <c>slotId:unit</c> into its slot id and unit number.
        /// </summary>
        /// <param name="id">The indicator id.</param>
        /// <param name="slotId">On success, the slot id.</param>
        /// <param name="unit">On success, the unit number.</param>
        /// <returns><c>true</c> when the id parses as a storage slot id + unit.</returns>
        private static bool TrySplitId(string id, out string slotId, out int unit)
        {
            slotId = string.Empty;
            unit = 0;
            int colon = id.LastIndexOf(':');
            if (colon <= 0 || colon >= id.Length - 1)
            {
                return false;
            }

            if (!int.TryParse(id.Substring(colon + 1), out unit))
            {
                return false;
            }

            slotId = id.Substring(0, colon);
            return true;
        }

        /// <summary>Builds the 2px vertical divider drawn between groups.</summary>
        private static Border CreateDivider()
        {
            return new Border
            {
                Width = 2,
                Height = 14,
                Background = DividerBrush,
                Margin = new Thickness(2, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        /// <summary>Builds a single LED (dot + label) for a snapshot indicator.</summary>
        private static LedRow CreateLed(DeviceActivitySample sample)
        {
            Border dot = new Border
            {
                Width = 9,
                Height = 9,
                CornerRadius = new CornerRadius(5),
                Background = IdleBrush,
                VerticalAlignment = VerticalAlignment.Center,
            };

            // Storage labels start dimmed (empty) until Paint sets the mounted state; serial labels normal.
            TextBlock text = new TextBlock
            {
                Text = sample.Label,
                FontSize = 11,
                Foreground = IsStorage(sample.Category) ? LabelDimBrush : LabelBrush,
                Margin = new Thickness(3, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };

            StackPanel container = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
            };
            container.Children.Add(dot);
            container.Children.Add(text);

            return new LedRow(container, dot, text, sample.Id);
        }

        /// <summary>
        /// One indicator's LED: its row, dot, label, and id. Class so its mutable mount/tooltip cache
        /// can be updated in place.
        /// </summary>
        private sealed class LedRow
        {
            /// <summary>The row (dot + label) added to the bar; also carries the tooltip.</summary>
            public readonly StackPanel Container;

            /// <summary>The coloured dot whose fill is repainted per tick.</summary>
            public readonly Border Dot;

            /// <summary>The label, dimmed when a storage bay is empty.</summary>
            public readonly TextBlock Text;

            /// <summary>The indicator id (<c>slotId:unit</c> for storage).</summary>
            public readonly string Id;

            /// <summary>Last mounted state applied, so the label/tooltip only update on change.</summary>
            public bool Mounted;

            /// <summary>Last tooltip text applied (also a "tooltip not yet set" flag when <c>null</c>).</summary>
            public string? TooltipText;

            /// <summary>
            /// Initializes a new <see cref="LedRow"/>.
            /// </summary>
            /// <param name="container">The row control.</param>
            /// <param name="dot">The coloured dot.</param>
            /// <param name="text">The label control.</param>
            /// <param name="id">The indicator id.</param>
            public LedRow(StackPanel container, Border dot, TextBlock text, string id)
            {
                Container = container;
                Dot = dot;
                Text = text;
                Id = id;
                Mounted = false;
                TooltipText = null;
            }
        }
    }
}
