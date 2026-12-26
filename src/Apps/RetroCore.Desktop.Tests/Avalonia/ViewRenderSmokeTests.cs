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
    /// Loads and renders EVERY view in the UI assembly under each theme.
    ///
    /// <para>Written as a reflection sweep rather than one test per view so a newly added panel is
    /// covered the day it lands, with no test to remember to write. It catches the failures that
    /// otherwise need someone to look at the screen: a bad style selector, a resource key that does
    /// not resolve, or a template that throws while loading — all of which happen at load time.</para>
    ///
    /// <para>Views needing a live machine or a constructed host are skipped by constructor shape:
    /// only parameterless views can be built here. That is a real limit, and it is reported rather
    /// than hidden, so the count is honest about what was actually exercised.</para>
    /// </summary>
    [TestFixture]
    public class ViewRenderSmokeTests
    {
        /// <summary>Every parameterless <see cref="UserControl"/> in the UI assembly.</summary>
        /// <returns>The view types this sweep can construct.</returns>
        private static List<Type> ConstructableViews()
        {
            Assembly asm = typeof(RetroCore.Desktop.App).Assembly;
            List<Type> views = new List<Type>();

            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types is null ? Array.Empty<Type>() : FilterNonNull(ex.Types); }

            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (t == null || t.IsAbstract || !t.IsPublic) continue;
                if (!typeof(UserControl).IsAssignableFrom(t)) continue;
                if (t.GetConstructor(Type.EmptyTypes) == null) continue;
                views.Add(t);
            }

            return views;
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

        /// <summary>There must be views to sweep — an empty sweep would pass while testing nothing.</summary>
        [AvaloniaTest]
        public void TheSweepActuallyFindsViews()
        {
            List<Type> views = ConstructableViews();

            TestContext.Out.WriteLine("Constructable views (" + views.Count + "):");
            for (int i = 0; i < views.Count; i++) TestContext.Out.WriteLine("  " + views[i].Name);

            Assert.That(views.Count, Is.GreaterThan(0),
                "No constructable views were found, so this sweep would pass without rendering anything.");
        }

        /// <summary>Every view must load and render under every built-in theme.</summary>
        [AvaloniaTest]
        public void EveryViewLoadsAndRendersUnderEveryTheme()
        {
            List<Type> views = ConstructableViews();
            List<string> failures = new List<string>();
            int rendered = 0;

            for (int t = 0; t < BuiltInThemes.All.Length; t++)
            {
                ThemeDefinition theme = BuiltInThemes.All[t];
                ThemeManager.Instance.ApplyTheme(theme, persist: false);

                for (int v = 0; v < views.Count; v++)
                {
                    Type view = views[v];
                    Window? host = null;
                    try
                    {
                        object instance = Activator.CreateInstance(view)!;
                        host = new Window
                        {
                            Width = 640,
                            Height = 480,
                            Content = instance,
                        };
                        host.Show();

                        // Force a layout pass so templates apply and styles are evaluated — the
                        // point where a bad selector or missing resource actually blows up.
                        host.Measure(new global::Avalonia.Size(640, 480));
                        host.Arrange(new global::Avalonia.Rect(0, 0, 640, 480));

                        rendered++;
                    }
                    catch (Exception ex)
                    {
                        failures.Add(view.Name + " [" + theme.Id + "]: "
                            + ex.GetType().Name + " " + ex.Message);
                    }
                    finally
                    {
                        try { host?.Close(); }
                        catch (Exception) { /* closing a half-built window must not mask the real failure */ }
                    }
                }
            }

            TestContext.Out.WriteLine("Rendered " + rendered + " view/theme combinations across "
                + BuiltInThemes.All.Length + " themes.");

            Assert.That(failures, Is.Empty,
                "These views failed to load or render:" + Environment.NewLine
                + string.Join(Environment.NewLine, failures));
        }
    }
}
