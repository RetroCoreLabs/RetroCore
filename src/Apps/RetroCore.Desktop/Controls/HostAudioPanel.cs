//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Hosting.Machines.Audio;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The Sound section of the machine settings window's Ports page: which host MIDI device the
    /// machine's MIDI OUT goes to, and which host recording device feeds its sound input
    /// (microphone), with the same settings as startup script lines.
    /// </summary>
    /// <remarks>
    /// <para>Only Avalonia controls live here. Reading and writing the settings is the shared
    /// <see cref="HostAudioScript"/> in Cli.Hosts; they are kept as the <c>audio.midi.out</c> and
    /// <c>audio.input</c> lines of the machine's startup script and nowhere else, and the shared
    /// <c>audio.*</c> commands apply them at every start.</para>
    /// <para>Both are dropdowns: "None" (the default, nothing is opened) and the devices this
    /// computer has now. A device the script names that is not there now stays in the list,
    /// marked so, so a saved setting is never hidden.</para>
    /// <para>Control names, for tests and automation: <c>audio-midi-out</c>, <c>audio-input</c> and
    /// the lines <c>audio-ini-line</c>.</para>
    /// </remarks>
    public sealed class HostAudioPanel : StackPanel
    {
        // ── Fields ──

        private const string NoneValue = "";

        private readonly ComboBox _midiOut;
        private readonly ComboBox _input;

        private readonly SelectableTextBlock _iniLine = new SelectableTextBlock
        {
            Name = "audio-ini-line",
            FontFamily = UiParts.MonoFont,
            TextWrapping = TextWrapping.Wrap,
        };

        // ── Constructors ──

        /// <summary>
        /// Builds the section.
        /// </summary>
        /// <param name="start">The settings the startup script holds now.</param>
        /// <param name="midiDevices">The host's MIDI output devices.</param>
        /// <param name="midiUnavailable">Why the host has no MIDI output, or null.</param>
        /// <param name="inputDevices">The host's recording devices.</param>
        /// <param name="inputUnavailable">Why the host cannot record, or null.</param>
        /// <param name="midiPortName">The machine's MIDI port, or null when it has none.</param>
        /// <param name="inputPortName">The machine's sound input, or null when it has none.</param>
        public HostAudioPanel(HostAudioScript start, IReadOnlyList<string> midiDevices, string? midiUnavailable,
            IReadOnlyList<string> inputDevices, string? inputUnavailable, string? midiPortName, string? inputPortName)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            Spacing = 6;
            Children.Add(UiParts.SectionTitle("Sound"));
            Children.Add(Note("Where the machine's MIDI OUT goes and what feeds its sound input (microphone), from this computer's devices. "
                + "None opens nothing. The settings are kept as audio.midi.out and audio.input lines in this machine's startup script and take effect when the machine starts."));

            _midiOut = Combo("audio-midi-out", midiDevices, start.MidiOut, "The machine's MIDI OUT goes nowhere.", "MIDI messages the guest sends play on this device.");
            Children.Add(Row("MIDI out", _midiOut));
            Children.Add(Note("Machine's MIDI port: " + (midiPortName ?? "none (this machine has no MIDI port, so nothing is opened)") + "."
                + (midiUnavailable != null ? " " + midiUnavailable : string.Empty)));

            _input = Combo("audio-input", inputDevices, start.Input, "The sound input hears silence.", "This device's sound reaches the machine's sound input.");
            Children.Add(Row("Sound input", _input));
            Children.Add(Note("Machine's sound input: " + (inputPortName ?? "none (this machine has no sound input, so nothing is opened)") + "."
                + (inputUnavailable != null ? " " + inputUnavailable : string.Empty)));

            Children.Add(Note("The same settings, as lines of the startup script:"));
            Children.Add(_iniLine);

            _midiOut.SelectionChanged += (_, _) => UpdateIniLine();
            _input.SelectionChanged += (_, _) => UpdateIniLine();
            UpdateIniLine();
        }

        // ── Properties ──

        /// <summary>
        /// Gets the settings shown, as lines of the startup script (empty when none is chosen), for
        /// the settings window's <c>.ini</c> page.
        /// </summary>
        public string IniText => _iniLine.Text ?? string.Empty;

        // ── Public methods ──

        /// <summary>
        /// Reads the settings the controls show.
        /// </summary>
        /// <returns>The settings.</returns>
        public HostAudioScript Read()
        {
            return new HostAudioScript
            {
                MidiOut = OptionChoiceCombo.ReadValue(_midiOut),
                Input = OptionChoiceCombo.ReadValue(_input),
            };
        }

        // ── Private methods ──

        private void UpdateIniLine()
        {
            List<string> lines = Read().Lines();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(lines[i]);
            }
            _iniLine.Text = sb.ToString();
        }

        // None, the devices, and the saved one when it is not there now.
        private static ComboBox Combo(string name, IReadOnlyList<string> devices, string current, string noneText, string deviceText)
        {
            List<OptionChoiceCombo.OptionChoice> choices = new List<OptionChoiceCombo.OptionChoice>(devices.Count + 2)
            {
                new OptionChoiceCombo.OptionChoice(NoneValue, noneText + " Nothing is opened.", "None"),
            };
            bool found = current.Length == 0;
            for (int i = 0; i < devices.Count; i++)
            {
                choices.Add(new OptionChoiceCombo.OptionChoice(devices[i], deviceText, devices[i]));
                if (string.Equals(devices[i], current, StringComparison.OrdinalIgnoreCase)) found = true;
            }
            if (!found)
            {
                choices.Add(new OptionChoiceCombo.OptionChoice(current, "The startup script names this device, but this computer does not have it now; the machine starts without it.", current + " (not found now)"));
            }
            ComboBox combo = OptionChoiceCombo.BuildFromChoices(choices, current);
            combo.Name = name;
            return combo;
        }

        private static TextBlock Note(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            };
        }

        private static StackPanel Row(string label, Control control)
        {
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = Themes.ThemeBrushes.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 120,
            });
            row.Children.Add(control);
            return row;
        }
    }
}
