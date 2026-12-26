//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using RetroCore.Desktop.Themes;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Opens every window in the UI assembly under the light and dark extremes of the theme set.
    ///
    /// <para>The <see cref="ViewRenderSmokeTests"/> sweep covers panels; this one covers the window
    /// chrome around them — the menu bar, the dock host, and the dialogs — which is where a
    /// restyle is most likely to break something a panel test cannot see.</para>
    ///
    /// <para>Two themes rather than all eight: a window is far heavier to build than a panel (the
    /// main window constructs a whole host and engine), and light-vs-dark is where a hard-coded
    /// colour shows up. The panel sweep already covers every theme.</para>
    /// </summary>
    [TestFixture]
    public class WindowRenderSmokeTests
    {
        /// <summary>Every parameterless <see cref="Window"/> in the UI assembly.</summary>
        /// <returns>The window types this sweep can construct.</returns>
        private static List<Type> ConstructableWindows()
        {
            Assembly asm = typeof(RetroCore.Desktop.App).Assembly;
            List<Type> windows = new List<Type>();

            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types is null ? Array.Empty<Type>() : FilterNonNull(ex.Types); }

            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (t == null || t.IsAbstract || !t.IsPublic) continue;
                if (!typeof(Window).IsAssignableFrom(t)) continue;
                if (t.GetConstructor(Type.EmptyTypes) == null) continue;
                windows.Add(t);
            }

            return windows;
        }

        /// <summary>Drop the nulls a partial reflection load leaves behind.</summary>
        /// <param name="types">Possibly-sparse type array.</param>
        /// <returns>Only the types that loaded.</returns>
        private static Type[] FilterNonNull(Type?[] types)
        {
            List<Type> ok = new List<Type>();
            for (int i = 0; i < types.Length; i++)
            {
                if (types[i] != null) ok.Add(types[i]!);
            }
            return ok.ToArray();
        }

        /// <summary>There must be windows to sweep — an empty sweep would pass while testing nothing.</summary>
        [AvaloniaTest]
        public void TheSweepActuallyFindsWindows()
        {
            List<Type> windows = ConstructableWindows();

            TestContext.Out.WriteLine("Constructable windows (" + windows.Count + "):");
            for (int i = 0; i < windows.Count; i++) TestContext.Out.WriteLine("  " + windows[i].Name);

            Assert.That(windows.Count, Is.GreaterThan(0),
                "No constructable windows were found, so this sweep would pass without opening anything.");
        }

        /// <summary>Every window must open and lay out under both a light and a dark theme.</summary>
        [AvaloniaTest]
        public void EveryWindowOpensUnderLightAndDark()
        {
            List<Type> windows = ConstructableWindows();
            ThemeDefinition[] themes = { BuiltInThemes.Dark, BuiltInThemes.Light };

            List<string> failures = new List<string>();
            int opened = 0;

            for (int t = 0; t < themes.Length; t++)
            {
                ThemeManager.Instance.ApplyTheme(themes[t], persist: false);

                for (int w = 0; w < windows.Count; w++)
                {
                    Type type = windows[w];
                    Window? window = null;
                    try
                    {
                        window = (Window)Activator.CreateInstance(type)!;
                        window.Show();

                        // Force layout so templates apply and every style selector is evaluated.
                        window.Measure(new global::Avalonia.Size(1024, 768));
                        window.Arrange(new global::Avalonia.Rect(0, 0, 1024, 768));

                        opened++;
                    }
                    catch (Exception ex)
                    {
                        failures.Add(type.Name + " [" + themes[t].Id + "]: "
                            + ex.GetType().Name + " " + ex.Message);
                    }
                    finally
                    {
                        try { window?.Close(); }
                        catch (Exception) { /* closing a half-built window must not mask the real failure */ }
                    }
                }
            }

            TestContext.Out.WriteLine("Opened " + opened + " window/theme combinations.");

            Assert.That(failures, Is.Empty,
                "These windows failed to open or lay out:" + Environment.NewLine
                + string.Join(Environment.NewLine, failures));
        }
    }
}
