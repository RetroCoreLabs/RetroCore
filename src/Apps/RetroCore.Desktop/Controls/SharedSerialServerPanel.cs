//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

using RetroCore.Hosting.Machines.Console;
using RetroCore.Abstractions.Network;
using RetroCore.Transports.Tcp;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The shared serial server section of the machine settings window's Ports page: whether the
    /// telnet and SSH sides start with the machine and on which port, who may connect over telnet,
    /// the menu key, the menu's top line and the SSH login, and the same settings as startup
    /// script lines.
    /// </summary>
    /// <remarks>
    /// <para>Only Avalonia controls live here. Reading, checking and writing the settings is the
    /// shared <see cref="SharedSerialServerScript"/> in Cli.Hosts, the same code the
    /// <c>console.mux.save</c> command uses; the settings are kept as the <c>console.mux</c> lines
    /// of the machine's startup script and nowhere else.</para>
    /// <para>Every setting with a fixed set of choices is a dropdown (telnet off / local network /
    /// any address, SSH off / on, the menu key); a port is a number field; only the free text
    /// (top line, user name, password, key file path) is typed.</para>
    /// <para>Control names, for tests and automation: <c>mux-telnet</c>, <c>mux-telnet-port</c>,
    /// <c>mux-ssh</c>, <c>mux-ssh-port</c>, <c>mux-key</c>, <c>mux-banner</c>,
    /// <c>mux-listen</c>, <c>mux-ssh-user</c>, <c>mux-ssh-password</c>, <c>mux-ssh-keys</c> and the lines
    /// <c>mux-ini-line</c>; the 3270 part (added 2026-12-02): <c>mux-3270</c>,
    /// <c>mux-3270-extended</c>, <c>mux-3270-wait</c>, <c>mux-3270-model</c>,
    /// <c>mux-3270-assign</c>, <c>mux-3270-grouped</c>, <c>mux-3270-busy-text</c>.</para>
    /// <para>Added 2026-11-18 (shared serial server design, "Settings").</para>
    /// </remarks>
    public sealed class SharedSerialServerPanel : StackPanel
    {
        // ── Fields ──

        private const string TelnetOff = "off";
        private const string TelnetLocal = "local";
        private const string TelnetAll = "all";
        private const string SshOff = "off";
        private const string SshOnValue = "on";

        private readonly ComboBox _telnet;
        private readonly NumericUpDown _telnetPort;
        private readonly ComboBox _ssh;
        private readonly NumericUpDown _sshPort;
        private readonly ComboBox _listen;
        private readonly ComboBox _key;
        private readonly TextBox _banner;
        private readonly TextBox _sshUser;
        private readonly TextBox _sshPassword;
        private readonly TextBox _sshKeys;
        private readonly ComboBox _mode3270;
        private readonly ComboBox _extended3270;
        private readonly NumericUpDown _wait3270;
        private readonly ComboBox _model3270;
        private readonly ComboBox _assign3270;
        private readonly ComboBox _grouped3270;
        private readonly TextBox _busy3270;

        private readonly SelectableTextBlock _iniLine = new SelectableTextBlock
        {
            Name = "mux-ini-line",
            FontFamily = UiParts.MonoFont,
            TextWrapping = TextWrapping.Wrap,
        };

        // ── Constructors ──

        /// <summary>
        /// Builds the section from the settings the machine's startup script holds now.
        /// </summary>
        /// <param name="start">The settings to show.</param>
        public SharedSerialServerPanel(SharedSerialServerScript start)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            Spacing = 6;
            Children.Add(UiParts.SectionTitle("Shared serial server"));
            Children.Add(new TextBlock
            {
                Text = "One telnet port and/or one SSH port for every serial port set to 'shared': a client connects, picks a free port from a list and "
                    + "types to the guest. The settings are kept as console.mux lines in this machine's startup script and take effect when the machine starts.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });

            _telnet = OptionChoiceCombo.BuildFromChoices(new List<OptionChoiceCombo.OptionChoice>
            {
                new OptionChoiceCombo.OptionChoice(TelnetOff, "No telnet side.", "Off"),
                new OptionChoiceCombo.OptionChoice(TelnetLocal, "Clients from this computer and the local network only (telnet has no login and sends everything in the clear).", "This computer and the local network"),
                new OptionChoiceCombo.OptionChoice(TelnetAll, "Clients from any address. Telnet has no login: anyone who can reach the port can use the shared ports.", "Any address"),
            }, !start.TelnetOn ? TelnetOff : (start.TelnetAnyAddress ? TelnetAll : TelnetLocal));
            _telnet.Name = "mux-telnet";
            _telnetPort = PortField("mux-telnet-port", start.TelnetPort);
            Children.Add(Row("Telnet", _telnet));
            Children.Add(Row("Telnet port", _telnetPort));

            // Which network cards the telnet and SSH sides listen on (console.mux.listen). Ronny,
            // 2026-12-10: own setting, default every card, a card by name means its IPv4 addresses.
            _listen = OptionChoiceCombo.BuildFromChoices(ListenChoices(start.ListenAddress), start.ListenAddress);
            _listen.Name = "mux-listen";
            Children.Add(Row("Listen on", _listen));

            _ssh = OptionChoiceCombo.BuildFromChoices(new List<OptionChoiceCombo.OptionChoice>
            {
                new OptionChoiceCombo.OptionChoice(SshOff, "No SSH side.", "Off"),
                new OptionChoiceCombo.OptionChoice(SshOnValue, "SSH with the login below; clients from any address. The host key is made once and kept in ssh-host-key.pem in the machine's folder.", "On"),
            }, start.SshOn ? SshOnValue : SshOff);
            _ssh.Name = "mux-ssh";
            _sshPort = PortField("mux-ssh-port", start.SshPort);
            Children.Add(Row("SSH", _ssh));
            Children.Add(Row("SSH port", _sshPort));

            List<OptionChoiceCombo.OptionChoice> keys = new List<OptionChoiceCombo.OptionChoice>(32);
            for (int b = 0; b < 0x20; b++)
            {
                string text = SharedSerialServerOptions.MenuKeyText((byte)b);
                if (!SharedSerialServerOptions.TryParseMenuKey(text, out _, out _)) continue;
                keys.Add(new OptionChoiceCombo.OptionChoice(text,
                    b == SharedSerialServerOptions.DefaultMenuKey ? "The default. That key then M brings the menu back; pressed twice it reaches the guest once." : "That key then M brings the menu back; pressed twice it reaches the guest once.",
                    text.Replace("ctrl-", "Ctrl+", StringComparison.Ordinal)));
            }
            _key = OptionChoiceCombo.BuildFromChoices(keys, SharedSerialServerOptions.MenuKeyText(start.MenuKey));
            _key.Name = "mux-key";
            Children.Add(Row("Menu key", _key));

            _banner = new TextBox { Name = "mux-banner", Text = start.Banner, MinWidth = 320, PlaceholderText = SharedSerialServerOptions.DefaultBanner };
            Children.Add(Row("Menu top line", _banner));

            _sshUser = new TextBox { Name = "mux-ssh-user", Text = start.SshUser, MinWidth = 200 };
            _sshPassword = new TextBox { Name = "mux-ssh-password", Text = start.SshPassword, MinWidth = 200, PasswordChar = '•' };
            _sshKeys = new TextBox { Name = "mux-ssh-keys", Text = start.SshKeyFile, MinWidth = 320, PlaceholderText = "authorized_keys file (one public key per line)" };
            Children.Add(Row("SSH user", _sshUser));
            Children.Add(Row("SSH password", _sshPassword));
            Children.Add(Row("SSH key file", KeyFileRow(_sshKeys)));
            Children.Add(new TextBlock
            {
                Text = "The password is kept as typed in the startup script, in your own settings folder.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });

            // 3270 terminals share the telnet port (serial-port-shared-server-design.md, "3270 terminals").
            SharedSerialServerOptions o = start.Options3270;
            Children.Add(UiParts.SectionTitle("3270 terminals"));
            Children.Add(new TextBlock
            {
                Text = "IBM 3270 display stations the machine shares are reached on the same telnet port: a TN3270 client (x3270, wc3270) gets a free station, "
                    + "any other client the serial port menu. The defaults work without changes.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });
            _mode3270 = OptionChoiceCombo.BuildFromChoices(new List<OptionChoiceCombo.OptionChoice>
            {
                new OptionChoiceCombo.OptionChoice("auto", "The default. On when the machine shares a 3270 display station: each telnet client is first asked what terminal it is.", "Auto"),
                new OptionChoiceCombo.OptionChoice("on", "Always ask each telnet client what terminal it is, even with no 3270 shared (a 3270 client is then turned away).", "On"),
                new OptionChoiceCombo.OptionChoice("off", "Never ask: every telnet client gets the serial port menu at once, as before 3270 terminals were added.", "Off"),
            }, o.Block3270Mode == SharedServer3270Mode.Auto ? "auto" : (o.Block3270Mode == SharedServer3270Mode.On ? "on" : "off"));
            _mode3270.Name = "mux-3270";
            Children.Add(Row("3270 mode", _mode3270));
            _extended3270 = OnOff("mux-3270-extended", o.Accept3270Extended,
                "Take terminal types ending in -E (extended attributes). The default.", "Turn away terminal types ending in -E.");
            Children.Add(Row("Extended (-E) types", _extended3270));
            _wait3270 = new NumericUpDown
            {
                Name = "mux-3270-wait",
                Minimum = 100,
                Maximum = 30000,
                Increment = 100,
                FormatString = "0",
                MinWidth = 160,
                Value = o.TerminalTypeWaitMilliseconds,
            };
            Children.Add(Row("Wait for type (ms)", _wait3270));
            List<OptionChoiceCombo.OptionChoice> models = new List<OptionChoiceCombo.OptionChoice>(4)
            {
                new OptionChoiceCombo.OptionChoice("2", "24 x 80. The default.", "Model 2"),
                new OptionChoiceCombo.OptionChoice("3", "32 x 80.", "Model 3"),
                new OptionChoiceCombo.OptionChoice("4", "43 x 80.", "Model 4"),
                new OptionChoiceCombo.OptionChoice("5", "27 x 132.", "Model 5"),
            };
            _model3270 = OptionChoiceCombo.BuildFromChoices(models, o.Default3270Model.ToString(CultureInfo.InvariantCulture));
            _model3270.Name = "mux-3270-model";
            Children.Add(Row("Model of IBM-3278", _model3270));
            _assign3270 = OptionChoiceCombo.BuildFromChoices(new List<OptionChoiceCombo.OptionChoice>
            {
                new OptionChoiceCombo.OptionChoice("first-free", "The default. A client that names no station gets the first free one of its model.", "First free station"),
                new OptionChoiceCombo.OptionChoice("named", "A client gets a station only when its terminal type names one or a group (IBM-3278-2@0C0).", "Only a named station"),
            }, o.Assign3270 == SharedServer3270Assign.FirstFree ? "first-free" : "named");
            _assign3270.Name = "mux-3270-assign";
            Children.Add(Row("Give stations", _assign3270));
            _grouped3270 = OnOff("mux-3270-grouped", o.Grouped3270ToAnyClient,
                "A client that names no group may get a station that is in a group.", "The default. A station in a group is kept for clients asking for that group.");
            Children.Add(Row("Grouped to any", _grouped3270));
            _busy3270 = new TextBox { Name = "mux-3270-busy-text", Text = o.Busy3270Text, MinWidth = 320, PlaceholderText = SharedSerialServerOptions.DefaultBusy3270Text };
            Children.Add(Row("Text when all busy", _busy3270));

            Children.Add(new TextBlock
            {
                Text = "The same settings, as lines of the startup script:",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });
            Children.Add(_iniLine);

            _telnet.SelectionChanged += (_, _) => UpdateIniLine();
            _ssh.SelectionChanged += (_, _) => UpdateIniLine();
            _listen.SelectionChanged += (_, _) => UpdateIniLine();
            _key.SelectionChanged += (_, _) => UpdateIniLine();
            _telnetPort.ValueChanged += (_, _) => UpdateIniLine();
            _sshPort.ValueChanged += (_, _) => UpdateIniLine();
            _mode3270.SelectionChanged += (_, _) => UpdateIniLine();
            _extended3270.SelectionChanged += (_, _) => UpdateIniLine();
            _model3270.SelectionChanged += (_, _) => UpdateIniLine();
            _assign3270.SelectionChanged += (_, _) => UpdateIniLine();
            _grouped3270.SelectionChanged += (_, _) => UpdateIniLine();
            _wait3270.ValueChanged += (_, _) => UpdateIniLine();
            _busy3270.PropertyChanged += OnTextPropertyChanged;
            // The Text property itself, not TextChanged: TextChanged is raised later, so the lines
            // would lag one change behind a value set from code.
            _banner.PropertyChanged += OnTextPropertyChanged;
            _sshUser.PropertyChanged += OnTextPropertyChanged;
            _sshPassword.PropertyChanged += OnTextPropertyChanged;
            _sshKeys.PropertyChanged += OnTextPropertyChanged;
            UpdateIniLine();
        }

        // ── Properties ──

        /// <summary>
        /// Gets the settings shown, as the lines of the startup script (empty when nothing is
        /// set), for the settings window's <c>.ini</c> page.
        /// </summary>
        public string IniText => _iniLine.Text ?? string.Empty;

        // ── Public methods ──

        /// <summary>
        /// Reads the settings the controls show.
        /// </summary>
        /// <returns>The settings; check them with <see cref="SharedSerialServerScript.Problem"/>.</returns>
        public SharedSerialServerScript Read()
        {
            string telnet = OptionChoiceCombo.ReadValue(_telnet);
            if (!SharedSerialServerOptions.TryParseMenuKey(OptionChoiceCombo.ReadValue(_key), out byte key, out _))
            {
                key = SharedSerialServerOptions.DefaultMenuKey;
            }
            SharedSerialServerScript script = new SharedSerialServerScript
            {
                TelnetOn = !string.Equals(telnet, TelnetOff, StringComparison.Ordinal),
                TelnetAnyAddress = string.Equals(telnet, TelnetAll, StringComparison.Ordinal),
                ListenAddress = OptionChoiceCombo.ReadValue(_listen),
                TelnetPort = _telnetPort.Value.HasValue ? (int)_telnetPort.Value.Value : 0,
                SshOn = string.Equals(OptionChoiceCombo.ReadValue(_ssh), SshOnValue, StringComparison.Ordinal),
                SshPort = _sshPort.Value.HasValue ? (int)_sshPort.Value.Value : 0,
                MenuKey = key,
                Banner = (_banner.Text ?? string.Empty).Trim(),
                SshUser = (_sshUser.Text ?? string.Empty).Trim(),
                SshPassword = _sshPassword.Text ?? string.Empty,
                SshKeyFile = (_sshKeys.Text ?? string.Empty).Trim(),
            };
            // The 3270 settings go through the same line rules as the console commands. A value
            // the rules refuse keeps its default here; the busy text is set as typed so
            // SharedSerialServerScript.Problem can name what is wrong with it.
            SharedSerialServerOptions o = script.Options3270;
            o.TryApply3270Setting(SharedSerialServerOptions.Line3270Mode, OptionChoiceCombo.ReadValue(_mode3270), out _);
            o.TryApply3270Setting(SharedSerialServerOptions.Line3270Extended, OptionChoiceCombo.ReadValue(_extended3270), out _);
            if (_wait3270.Value.HasValue)
            {
                o.TryApply3270Setting(SharedSerialServerOptions.Line3270Wait, ((int)_wait3270.Value.Value).ToString(CultureInfo.InvariantCulture), out _);
            }
            o.TryApply3270Setting(SharedSerialServerOptions.Line3270Model, OptionChoiceCombo.ReadValue(_model3270), out _);
            o.TryApply3270Setting(SharedSerialServerOptions.Line3270Assign, OptionChoiceCombo.ReadValue(_assign3270), out _);
            o.TryApply3270Setting(SharedSerialServerOptions.Line3270GroupedToAny, OptionChoiceCombo.ReadValue(_grouped3270), out _);
            string busy = (_busy3270.Text ?? string.Empty).Trim();
            o.Busy3270Text = busy.Length == 0 ? SharedSerialServerOptions.DefaultBusy3270Text : busy;
            return script;
        }

        // ── Private methods ──

        // all, local, each network card that is up, and the script's own value when it is none
        // of those (a written address, or a card that is not up now), so it is never lost.
        private static List<OptionChoiceCombo.OptionChoice> ListenChoices(string current)
        {
            List<OptionChoiceCombo.OptionChoice> choices = new List<OptionChoiceCombo.OptionChoice>
            {
                new OptionChoiceCombo.OptionChoice(HostListenAddresses.All, "The default. Every network card of this computer.", "All network cards"),
                new OptionChoiceCombo.OptionChoice(HostListenAddresses.Local, "This computer only: no other computer can reach the server.", "This computer only"),
            };
            bool found = string.Equals(current, HostListenAddresses.All, StringComparison.OrdinalIgnoreCase)
                || string.Equals(current, HostListenAddresses.Local, StringComparison.OrdinalIgnoreCase);
            List<HostNetworkCard> cards = HostListenAddresses.Cards();
            for (int i = 0; i < cards.Count; i++)
            {
                StringBuilder addresses = new StringBuilder();
                for (int a = 0; a < cards[i].Addresses.Count; a++)
                {
                    if (a > 0) addresses.Append(", ");
                    addresses.Append(cards[i].Addresses[a]);
                }
                choices.Add(new OptionChoiceCombo.OptionChoice(cards[i].Name, "Only this card's IPv4 addresses: " + addresses + ".", cards[i].Name));
                if (string.Equals(current, cards[i].Name, StringComparison.OrdinalIgnoreCase)) found = true;
            }
            if (!found && !string.IsNullOrWhiteSpace(current))
            {
                choices.Add(new OptionChoiceCombo.OptionChoice(current, "As the startup script says it (an address, or a card that is not up now).", current));
            }
            return choices;
        }

        private void OnTextPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == TextBox.TextProperty)
            {
                UpdateIniLine();
            }
        }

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

        // An on/off dropdown with a description for each.
        private static ComboBox OnOff(string name, bool on, string onText, string offText)
        {
            ComboBox combo = OptionChoiceCombo.BuildFromChoices(new List<OptionChoiceCombo.OptionChoice>
            {
                new OptionChoiceCombo.OptionChoice("on", onText, "On"),
                new OptionChoiceCombo.OptionChoice("off", offText, "Off"),
            }, on ? "on" : "off");
            combo.Name = name;
            return combo;
        }

        private static NumericUpDown PortField(string name, int value)
        {
            return new NumericUpDown
            {
                Name = name,
                Minimum = 1,
                Maximum = 65535,
                Increment = 1,
                FormatString = "0",
                MinWidth = 160,
                Value = value >= 1 && value <= 65535 ? value : (decimal?)null,
            };
        }

        // The key file box with a Browse button.
        private StackPanel KeyFileRow(TextBox path)
        {
            Button browse = new Button { Content = "Browse…" };
            browse.Click += async (_, _) =>
            {
                IStorageProvider? storage = TopLevel.GetTopLevel(this)?.StorageProvider;
                if (storage == null) return;
                IReadOnlyList<IStorageFile> picked = await storage.OpenFilePickerAsync(
                    new FilePickerOpenOptions { AllowMultiple = false, Title = "SSH key file (authorized_keys)" });
                if (picked != null && picked.Count > 0)
                {
                    string? local = picked[0].TryGetLocalPath();
                    if (!string.IsNullOrEmpty(local)) path.Text = local;
                }
            };
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(path);
            row.Children.Add(browse);
            return row;
        }

        // A label and a control side by side.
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
