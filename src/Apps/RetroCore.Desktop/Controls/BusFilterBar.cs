//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The filter row above the records of a bus: what is shown and what is hidden. The filter is one line of text in
    /// the words the bus hands out (<see cref="IBusFilterFields"/>), and every part of it can be clicked together:
    /// "Add" offers each word of the bus as "show only" or "hide", "Saved" keeps filters under a name.
    /// </summary>
    /// <remarks>
    /// The row changes nothing in the machine. It tells its owner the new filter (<see cref="Changed"/>), and the
    /// owner reads the records through it. "Record only this" asks the owner to make the same text the filter of
    /// what the bus records.
    /// </remarks>
    public sealed class BusFilterBar : UserControl
    {
        private readonly TextBox _text;
        private readonly Button _add;
        private readonly Button _saved;
        private readonly Button _clear;
        private readonly Button _record;
        private readonly StackPanel _saveRow;
        private readonly TextBox _name;
        private readonly TextBlock _error;
        private readonly List<string> _choices = new List<string>();
        private IBusFilterFields? _fields;
        private string _kind = string.Empty;
        private BusFilterStore? _store;
        private string _applied = string.Empty;
        private bool _syncing;
        private MenuFlyout? _openMenu;

        /// <summary>Told the filter the user made.</summary>
        /// <param name="text">The filter; empty to show everything.</param>
        public delegate void FilterChanged(string text);

        /// <summary>Raised when the user changed the filter for what is shown.</summary>
        public event FilterChanged? Changed;

        /// <summary>Raised when the user wants the bus to record only what the filter shows.</summary>
        public event FilterChanged? RecordOnlyWanted;

        /// <summary>Makes the row.</summary>
        /// <param name="canRecord">
        /// True when the filter can be made what the bus records with; false on the page of all buses and for
        /// transfers, which are not recorded one by one.
        /// </param>
        /// <param name="what">What the row filters, in the plural: <c>records</c> or <c>transfers</c>.</param>
        /// <param name="example">A filter to show as an example in the empty field.</param>
        public BusFilterBar(bool canRecord, string what, string example)
        {
            _text = new TextBox { PlaceholderText = "Show only, e.g. " + example, MinWidth = 220, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(_text, "Filter for the " + what + " shown");
            ToolTip.SetTip(_text, "Show only the " + what + " that fit. A term is word:value; a minus sign in front hides. Enter applies it.");
            _text.KeyDown += OnTextKey;
            _text.LostFocus += (_, _) => ApplyTyped();

            _add = Choice("Add", "Pick what to show only, or what to hide, from the words there are");
            _add.Click += (_, _) => OpenAddMenu();
            _saved = Choice("Saved", "Use a saved filter, or save this one under a name");
            _saved.Click += (_, _) => OpenSavedMenu();
            _clear = Choice("Show all", "Take the filter away: everything is shown again");
            _clear.Click += (_, _) => Text = string.Empty;
            _record = Choice("Record only this", "Make this the filter of what the bus records, so its store is not filled with the rest");
            _record.IsVisible = canRecord;
            _record.Click += (_, _) => { if (_applied.Length > 0) RecordOnlyWanted?.Invoke(_applied); };

            _name = new TextBox { PlaceholderText = "name", Width = 140, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(_name, "Name to save the filter under");
            _name.KeyDown += OnNameKey;
            Button save = Choice("Save", "Save the filter under this name");
            save.Click += (_, _) => SaveTyped();
            Button cancel = Choice("Cancel", "Do not save");
            cancel.Click += (_, _) => _saveRow!.IsVisible = false;
            _saveRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = false };
            _saveRow.Children.Add(UiParts.Text("Save as"));
            _saveRow.Children.Add(_name);
            _saveRow.Children.Add(save);
            _saveRow.Children.Add(cancel);

            _error = UiParts.Text(string.Empty, "ErrorPanelTextBrush");
            _error.TextWrapping = TextWrapping.Wrap;
            _error.TextTrimming = TextTrimming.None;
            _error.IsVisible = false;

            Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto"), ColumnSpacing = 8 };
            Control[] parts = { _text, _add, _saved, _clear, _record };
            for (int i = 0; i < parts.Length; i++)
            {
                Grid.SetColumn(parts[i], i);
                row.Children.Add(parts[i]);
            }
            StackPanel root = new StackPanel { Spacing = 4 };
            root.Children.Add(row);
            root.Children.Add(_saveRow);
            root.Children.Add(_error);
            Content = root;
            Draw();
        }

        /// <summary>
        /// Gets or sets the filter for what is shown. Setting it tells the owner, as a click does.
        /// </summary>
        public string Text
        {
            get => _applied;
            set
            {
                string text = (value ?? string.Empty).Trim();
                _syncing = true;
                _text.Text = text;
                _syncing = false;
                if (text == _applied)
                {
                    return;
                }
                _applied = text;
                Draw();
                Changed?.Invoke(text);
            }
        }

        /// <summary>Gets why the filter was refused; empty when it was taken.</summary>
        public string ErrorText => _error.IsVisible ? _error.Text ?? string.Empty : string.Empty;

        /// <summary>
        /// Gets or sets where the saved filters are kept: the user's own file until a test names another.
        /// </summary>
        public BusFilterStore Store
        {
            get => _store ??= BusFilterStore.ForUser();
            set => _store = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>
        /// Gets the terms the "Add" menu offers to show only, in the order of the menu: every value of every word
        /// of names the bus has. The same terms with a minus sign are offered to hide.
        /// </summary>
        public IReadOnlyList<string> AddChoices => _choices;

        /// <summary>Gets whether the row for a name to save under is open.</summary>
        public bool IsNaming => _saveRow.IsVisible;

        /// <summary>Names the bus whose records the row filters, so its menus offer that bus's words.</summary>
        /// <param name="fields">The bus's filter words; null when it has none or several buses are shown.</param>
        /// <param name="kind">The kind of bus the saved filters are for; empty on the page of all buses.</param>
        public void SetBus(IBusFilterFields? fields, string kind)
        {
            if (ReferenceEquals(fields, _fields) && kind == _kind)
            {
                return;
            }
            _fields = fields;
            _kind = kind;
            _choices.Clear();
            IReadOnlyList<BusFilterField>? list = fields?.FilterFields;
            for (int i = 0; list != null && i < list.Count; i++)
            {
                for (int v = 0; list[i].Form == BusFilterFieldForm.Names && v < list[i].Values.Length; v++)
                {
                    _choices.Add(list[i].Key + ":" + list[i].Values[v].Name);
                }
            }
            Draw();
        }

        /// <summary>Shows why the owner could not use the filter, or takes the words away.</summary>
        /// <param name="error">The reason in plain words; empty when the filter is in use.</param>
        public void ShowError(string error)
        {
            _error.Text = error;
            _error.IsVisible = error.Length > 0;
        }

        /// <summary>Adds one term to the filter, as a click in the "Add" menu or on a record does.</summary>
        /// <param name="term">The term: <c>kind:bytes</c> to show only, <c>-kind:bytes</c> to hide.</param>
        public void Add(string term)
        {
            Text = BusFilterEdit.Add(_applied, term);
        }

        /// <summary>Gives the names of the filters saved for this kind of bus.</summary>
        /// <returns>The names, in the order they were saved.</returns>
        public IReadOnlyList<string> SavedNames()
        {
            List<BusSavedFilter> saved = ReadSaved();
            List<string> names = new List<string>(saved.Count);
            for (int i = 0; i < saved.Count; i++)
            {
                names.Add(saved[i].Name);
            }
            return names;
        }

        /// <summary>Saves the filter under a name, for this kind of bus.</summary>
        /// <param name="name">The name.</param>
        /// <returns>True when saved; false says why in <see cref="ErrorText"/>.</returns>
        public bool SaveAs(string name)
        {
            if (_kind.Length == 0)
            {
                ShowError("A filter for records is saved for one kind of bus. Open the page of a bus to save one.");
                return false;
            }
            if (!Store.TrySave(_kind, (name ?? string.Empty).Trim(), _applied, out string error))
            {
                ShowError(error);
                return false;
            }
            ShowError(string.Empty);
            _saveRow.IsVisible = false;
            return true;
        }

        /// <summary>Makes a saved filter the filter for what is shown.</summary>
        /// <param name="name">The name it was saved under.</param>
        /// <returns>True when there is such a filter for this kind of bus.</returns>
        public bool UseSaved(string name)
        {
            if (!Store.TryGet(_kind, name, out string text))
            {
                ShowError("No filter '" + name + "' is saved here.");
                return false;
            }
            Text = text;
            return true;
        }

        /// <summary>Takes a saved filter away, without asking.</summary>
        /// <param name="name">The name it was saved under.</param>
        /// <returns>True when it was there and is gone.</returns>
        public bool DeleteSaved(string name)
        {
            bool gone = Store.TryDelete(_kind, name, out string error);
            ShowError(error);
            return gone;
        }

        /// <summary>Opens the "Add" menu, as a click on its button does.</summary>
        public void OpenAddMenu() => Open(AddMenu(), _add);

        /// <summary>Opens the "Saved" menu, as a click on its button does.</summary>
        public void OpenSavedMenu() => Open(SavedMenu(), _saved);

        /// <summary>Closes the menu of the row that is open, if one is.</summary>
        public void CloseMenu()
        {
            _openMenu?.Hide();
            _openMenu = null;
        }

        /// <summary>Opens the row that asks for a name to save the filter under.</summary>
        public void AskName()
        {
            _name.Text = string.Empty;
            _saveRow.IsVisible = true;
            _name.Focus();
        }

        private void Open(MenuFlyout menu, Control at)
        {
            CloseMenu();
            _openMenu = menu;
            menu.ShowAt(at);
        }

        private static Button Choice(string words, string tip)
        {
            Button button = new Button { Content = words, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            button.Classes.Add("list-choice");
            AutomationProperties.SetName(button, words);
            ToolTip.SetTip(button, tip);
            return button;
        }

        private void Draw()
        {
            bool has = _applied.Length > 0;
            _clear.IsEnabled = has;
            _record.IsEnabled = has;
            _add.IsEnabled = _fields != null;
            _saved.IsEnabled = _kind.Length > 0;
            _text.Classes.Set("chosen", has);
        }

        private void OnTextKey(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ApplyTyped();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                _syncing = true;
                _text.Text = _applied;
                _syncing = false;
                e.Handled = true;
            }
        }

        private void OnNameKey(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                SaveTyped();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                _saveRow.IsVisible = false;
                e.Handled = true;
            }
        }

        private void ApplyTyped()
        {
            if (!_syncing)
            {
                Text = _text.Text ?? string.Empty;
            }
        }

        private void SaveTyped() => SaveAs(_name.Text ?? string.Empty);

        private List<BusSavedFilter> ReadSaved()
        {
            List<BusSavedFilter> saved = new List<BusSavedFilter>();
            if (_kind.Length > 0)
            {
                Store.List(_kind, saved);
            }
            return saved;
        }

        // "Show only" and "Hide", each with the words of the bus and their values.
        private MenuFlyout AddMenu()
        {
            MenuFlyout menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            menu.Items.Add(FieldsMenu("Show only", string.Empty));
            menu.Items.Add(FieldsMenu("Hide", "-"));
            return menu;
        }

        private MenuItem FieldsMenu(string header, string sign)
        {
            MenuItem top = new MenuItem { Header = header };
            IReadOnlyList<BusFilterField>? list = _fields?.FilterFields;
            for (int i = 0; list != null && i < list.Count; i++)
            {
                BusFilterField field = list[i];
                MenuItem item = new MenuItem { Header = field.Key + "  \u2013  " + field.Description };
                if (field.Form == BusFilterFieldForm.Names)
                {
                    for (int v = 0; v < field.Values.Length; v++)
                    {
                        string term = sign + field.Key + ":" + field.Values[v].Name;
                        MenuItem value = new MenuItem { Header = field.Values[v].Name + "  \u2013  " + field.Values[v].Description };
                        value.Click += (_, _) => Add(term);
                        item.Items.Add(value);
                    }
                }
                else
                {
                    // A number cannot be picked from a list: the word is put in the field and the number is typed.
                    string start = sign + field.Key + ":";
                    item.Header = field.Key + ":  type " + field.ValueWords();
                    item.Click += (_, _) => TypeAfter(start);
                }
                top.Items.Add(item);
            }
            return top;
        }

        // Puts the start of a term at the end of the field and the cursor behind it.
        private void TypeAfter(string start)
        {
            string text = (_text.Text ?? string.Empty).TrimEnd();
            _syncing = true;
            _text.Text = (text.Length > 0 ? text + " " : string.Empty) + start;
            _syncing = false;
            _text.Focus();
            _text.CaretIndex = _text.Text.Length;
        }

        private MenuFlyout SavedMenu()
        {
            MenuFlyout menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            List<BusSavedFilter> saved = ReadSaved();
            for (int i = 0; i < saved.Count; i++)
            {
                string name = saved[i].Name;
                MenuItem use = new MenuItem { Header = name + "    " + saved[i].Text };
                use.Click += (_, _) => UseSaved(name);
                menu.Items.Add(use);
            }
            if (saved.Count == 0)
            {
                menu.Items.Add(new MenuItem { Header = "No filter is saved here yet", IsEnabled = false });
            }
            menu.Items.Add(new Separator());
            MenuItem save = new MenuItem { Header = "Save this filter as\u2026", IsEnabled = _applied.Length > 0 };
            save.Click += (_, _) => AskName();
            menu.Items.Add(save);
            if (saved.Count > 0)
            {
                MenuItem delete = new MenuItem { Header = "Delete a saved filter" };
                for (int i = 0; i < saved.Count; i++)
                {
                    string name = saved[i].Name;
                    MenuItem one = new MenuItem { Header = name + "\u2026" };
                    one.Click += (_, _) => AskAndDelete(name);
                    delete.Items.Add(one);
                }
                menu.Items.Add(delete);
            }
            return menu;
        }

        private async void AskAndDelete(string name)
        {
            Window? window = TopLevel.GetTopLevel(this) as Window;
            if (window == null)
            {
                return;
            }
            bool sure = await Dialogs.ConfirmAsync(window, new DialogRequest
            {
                AppName = "RetroCore",
                Kind = DialogKind.Question,
                Heading = "Delete the saved filter '" + name + "'?",
                Text = "The filter in use now stays as it is.",
                Buttons = new[] { "Delete" },
                Cancel = "Keep",
                Danger = true,
            });
            if (sure)
            {
                DeleteSaved(name);
            }
        }
    }
}
