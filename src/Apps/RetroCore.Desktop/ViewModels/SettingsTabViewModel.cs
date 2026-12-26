//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using RetroCore.Desktop.Views;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.ViewModels
{
    /// <summary>
    /// The Settings tab: RetroFrame's settings page as a document beside the machine's display, with
    /// Save and Cancel.
    /// </summary>
    /// <remarks>
    /// Ronny, 2026-12-03: nothing in Settings is stored until Save, and Cancel throws the changes
    /// away. RetroCore's own pages (<see cref="SettingsPages"/>) keep their changes in their controls;
    /// Save stores them, Cancel fills the controls again from what is stored. A tab closed without
    /// Save stores nothing: the next one is built from what is stored. RetroFrame's Appearance page
    /// (theme, coloured icons) changes at once, as it does in every app that uses RetroFrame.
    /// </remarks>
    public sealed class SettingsTabViewModel : Document
    {
        /// <summary>The control that made the pages and keeps their changes; never shown itself.</summary>
        private readonly SettingsPages _pages;

        /// <summary>
        /// True once the question about unsaved changes was answered with Save or Don't save, so the
        /// close that follows goes through.
        /// </summary>
        private bool _closeAnswered;

        /// <summary>Called when the user closed the tab.</summary>
        public delegate void TabClosed();

        /// <summary>Called after the settings were stored.</summary>
        public delegate void SettingsSaved();

        /// <summary>Called when the user closes the tab while it has changes not saved.</summary>
        /// <param name="tab">The tab; it stays open until <see cref="SaveAndClose"/> or <see cref="ThrowAwayAndClose"/>.</param>
        public delegate void UnsavedCloseAsked(SettingsTabViewModel tab);

        /// <summary>Raised when the user closed the tab.</summary>
        public event TabClosed? Closed;

        /// <summary>Raised after Save stored the settings.</summary>
        public event SettingsSaved? Saved;

        /// <summary>
        /// Raised instead of closing when the tab is closed with changes not saved; the owner asks
        /// "Save changes before closing?" (Ronny, 2026-12-03). With no handler the tab closes and the
        /// changes are lost.
        /// </summary>
        public event UnsavedCloseAsked? CloseAsked;

        /// <summary>
        /// Initializes a new instance of the <see cref="SettingsTabViewModel"/> class.
        /// </summary>
        /// <param name="settings">The page.</param>
        /// <param name="pages">The control that made the sections.</param>
        public SettingsTabViewModel(SettingsTab settings, SettingsPages pages)
        {
            Id = "Settings";
            Title = "Settings";
            CanFloat = false;
            CanPin = false;
            Settings = settings;
            _pages = pages;
            settings.SaveCommand = new RelayCommand(OnSaveCommand);
            settings.CancelCommand = new RelayCommand(Cancel);
        }

        /// <summary>Gets the page.</summary>
        public SettingsTab Settings { get; }

        /// <summary>Gets whether a page was changed since the last Save or Cancel.</summary>
        public bool HasChanges
        {
            get { return _pages.HasChanges; }
        }

        /// <summary>
        /// Stores every change (the Save button). What failed shows in the tab's error strip; what is
        /// only used from the next launch shows in its restart bar.
        /// </summary>
        /// <returns>What could not be stored, or null when all of it was.</returns>
        public string? Save()
        {
            string? problem = _pages.Save(out string? restart);
            Settings.ErrorMessage = problem;
            if (problem != null) return problem;

            // A restart still needed for an earlier save stays on the bar.
            if (restart != null) Settings.RestartMessage = restart;
            Saved?.Invoke();
            return null;
        }

        /// <summary>Throws away every change since the last Save (the Cancel button).</summary>
        public void Cancel()
        {
            _pages.Cancel();
            Settings.ErrorMessage = null;
        }

        /// <summary>
        /// Stores every change and closes the tab (Save in the question on closing). When something
        /// could not be stored the tab stays open and shows it in its error strip.
        /// </summary>
        /// <returns>True when it closed.</returns>
        public bool SaveAndClose()
        {
            if (Save() != null) return false;
            CloseNow();
            return true;
        }

        /// <summary>Throws the changes away and closes the tab (Don't save in the question on closing).</summary>
        public void ThrowAwayAndClose()
        {
            Cancel();
            CloseNow();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// With changes not saved the tab stays open and <see cref="CloseAsked"/> is raised; the
        /// answer closes it through <see cref="SaveAndClose"/> or <see cref="ThrowAwayAndClose"/>.
        /// </remarks>
        public override bool OnClose()
        {
            UnsavedCloseAsked? ask = CloseAsked;
            if (!_closeAnswered && ask != null && HasChanges)
            {
                ask(this);
                return false;
            }

            _closeAnswered = false;
            Closed?.Invoke();
            return base.OnClose();
        }

        /// <summary>Closes the tab through the dock, without asking again.</summary>
        private void CloseNow()
        {
            _closeAnswered = true;
            if (Factory != null)
            {
                Factory.CloseDockable(this);
            }
            else
            {
                OnClose();
            }
        }

        private void OnSaveCommand()
        {
            Save();
        }
    }
}
