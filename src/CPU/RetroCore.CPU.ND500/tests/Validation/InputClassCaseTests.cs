//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using global::Newtonsoft.Json.Linq;
using NUnit.Framework;
using RetroCore.CPU.ND500.Tests.Models;
using RetroCore.CPU.ND500.Tests.Validation.Generators;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// The cases of <see cref="InputClassCaseGenerator"/> that stand alone, run on the processor of this package.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public class InputClassCaseTests
    {
        private const int Shown = 25;

        private static readonly List<JObject> s_cases = InputClassCaseGenerator.AllCases();

        /// <summary>
        /// The groups of cases: the part of the name before the first underscore.
        /// </summary>
        /// <returns>
        /// The names, in the order of the cases.
        /// </returns>
        private static List<string> Groups()
        {
            var groups = new List<string>();
            for (int i = 0; i < s_cases.Count; i++)
            {
                string group = GroupOf(s_cases[i]);
                if (!groups.Contains(group))
                {
                    groups.Add(group);
                }
            }
            return groups;
        }

        private static string GroupOf(JObject one)
        {
            string name = (string)one["name"];
            return name.Substring(0, name.IndexOf('_', StringComparison.Ordinal));
        }

        /// <summary>
        /// Every case of a group gives the registers, the memory, the status and the trap of the rule.
        /// </summary>
        /// <param name="group">
        /// The group.
        /// </param>
        [TestCaseSource(nameof(Groups))]
        public void GroupRunsAsTheRuleSays(string group)
        {
            var wrong = new StringBuilder();
            int failed = 0;
            for (int i = 0; i < s_cases.Count; i++)
            {
                if (GroupOf(s_cases[i]) != group)
                {
                    continue;
                }
                ND500Test test = s_cases[i].ToObject<ND500Test>();
                var result = ND500OpcodeTester.ExecuteTest(test, i);
                if (!result.Passed)
                {
                    failed++;
                    if (failed <= Shown)
                    {
                        wrong.AppendLine($"{test.Name}: {test.Assembly}: {string.Join("; ", result.Errors)}");
                    }
                }
            }

            Assert.That(failed, Is.Zero, $"{failed} cases, the first:{Environment.NewLine}{wrong}");
        }

        /// <summary>
        /// No two cases have the same name, so that a name found in a report is one case.
        /// </summary>
        [Test]
        public void NamesAreDifferent()
        {
            var names = new HashSet<string>();
            var twice = new StringBuilder();
            for (int i = 0; i < s_cases.Count; i++)
            {
                if (!names.Add((string)s_cases[i]["name"]))
                {
                    twice.AppendLine((string)s_cases[i]["name"]);
                }
            }

            Assert.That(twice.ToString(), Is.Empty);
        }
    }
}
