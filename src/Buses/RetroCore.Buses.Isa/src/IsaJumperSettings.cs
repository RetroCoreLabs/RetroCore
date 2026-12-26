//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// The jumper values of one card: every jumper the card declares with
    /// <see cref="IsaJumperAttribute"/>, each set to one of its choices.
    /// </summary>
    /// <remarks>
    /// A new set holds the factory settings. <see cref="Set"/> refuses a jumper the card does not
    /// have and a value that is not one of the jumper's choices, so a card never sees a setting
    /// its manual does not list.
    /// </remarks>
    public sealed class IsaJumperSettings
    {
        private readonly Type _cardType;
        private readonly IsaJumperAttribute[] _jumpers;
        private readonly string[] _values;

        // Builds a set over the given jumpers, each at its factory setting.
        private IsaJumperSettings(Type cardType, IsaJumperAttribute[] jumpers)
        {
            _cardType = cardType;
            _jumpers = jumpers;
            _values = new string[jumpers.Length];
            for (int i = 0; i < jumpers.Length; i++)
            {
                _values[i] = jumpers[i].Default;
            }
        }

        /// <summary>
        /// Gets the card type these settings belong to.
        /// </summary>
        public Type CardType => _cardType;

        /// <summary>
        /// Gets the number of jumpers on the card.
        /// </summary>
        public int Count => _jumpers.Length;

        /// <summary>
        /// Gets the factory settings of a card type.
        /// </summary>
        /// <param name="cardType">
        /// A class that carries <see cref="IsaJumperAttribute"/> declarations.
        /// </param>
        /// <returns>
        /// A new set with every jumper at its default.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="cardType"/> is null.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a jumper's default is not one of its choices, or two jumpers share a name
        /// (a mistake in the card's declarations).
        /// </exception>
        public static IsaJumperSettings Defaults(Type cardType)
        {
            if (cardType == null) throw new ArgumentNullException(nameof(cardType));
            IsaJumperAttribute[] jumpers = GetJumpers(cardType);
            for (int i = 0; i < jumpers.Length; i++)
            {
                if (!IsChoice(jumpers[i], jumpers[i].Default))
                {
                    throw new InvalidOperationException(
                        cardType.Name + ": the default '" + jumpers[i].Default + "' of jumper '" + jumpers[i].Name +
                        "' is not one of its choices (" + jumpers[i].Choices + ").");
                }
                for (int j = 0; j < i; j++)
                {
                    if (string.Equals(jumpers[i].Name, jumpers[j].Name, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(cardType.Name + " declares jumper '" + jumpers[i].Name + "' twice.");
                    }
                }
            }
            return new IsaJumperSettings(cardType, jumpers);
        }

        /// <summary>
        /// Gets the jumper declarations of a card type, in the order they are declared.
        /// </summary>
        /// <param name="cardType">
        /// The card's class.
        /// </param>
        /// <returns>
        /// The declarations; empty for a card without jumpers.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="cardType"/> is null.
        /// </exception>
        public static IsaJumperAttribute[] GetJumpers(Type cardType)
        {
            if (cardType == null) throw new ArgumentNullException(nameof(cardType));
            Attribute[] found = Attribute.GetCustomAttributes(cardType, typeof(IsaJumperAttribute), false);
            IsaJumperAttribute[] jumpers = new IsaJumperAttribute[found.Length];
            for (int i = 0; i < found.Length; i++)
            {
                jumpers[i] = (IsaJumperAttribute)found[i];
            }
            return jumpers;
        }

        /// <summary>
        /// Gets the declaration of one jumper by its position.
        /// </summary>
        /// <param name="index">
        /// 0 to <see cref="Count"/> minus 1.
        /// </param>
        /// <returns>
        /// The jumper's declaration.
        /// </returns>
        public IsaJumperAttribute Jumper(int index) => _jumpers[index];

        /// <summary>
        /// Gets the value of one jumper.
        /// </summary>
        /// <param name="name">
        /// The jumper's name.
        /// </param>
        /// <returns>
        /// The value, written as in the jumper's choices.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when the card has no jumper called <paramref name="name"/>.
        /// </exception>
        public string Get(string name)
        {
            return _values[IndexOf(name)];
        }

        /// <summary>
        /// Gets the value of a jumper whose choices are numbers, as a number: hexadecimal when the
        /// jumper is declared <see cref="IsaJumperAttribute.Hex"/>, decimal otherwise.
        /// </summary>
        /// <param name="name">
        /// The jumper's name.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when the card has no jumper called <paramref name="name"/>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the value is not a number.
        /// </exception>
        public int GetNumber(string name)
        {
            int index = IndexOf(name);
            NumberStyles style = _jumpers[index].Hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None;
            if (!int.TryParse(_values[index], style, CultureInfo.InvariantCulture, out int value))
            {
                throw new InvalidOperationException(
                    _cardType.Name + ": jumper '" + name + "' is '" + _values[index] + "', which is not a number.");
            }
            return value;
        }

        /// <summary>
        /// Sets one jumper.
        /// </summary>
        /// <param name="name">
        /// The jumper's name.
        /// </param>
        /// <param name="value">
        /// One of the jumper's choices (upper or lower case).
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when the card has no jumper called <paramref name="name"/>, or
        /// <paramref name="value"/> is not one of its choices.
        /// </exception>
        public void Set(string name, string value)
        {
            int index = IndexOf(name);
            IsaJumperAttribute jumper = _jumpers[index];
            string[] choices = jumper.GetChoices();
            for (int i = 0; i < choices.Length; i++)
            {
                if (string.Equals(choices[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    _values[index] = choices[i];
                    return;
                }
            }
            throw new ArgumentException(
                "Jumper '" + name + "' (" + jumper.Label + ") can be " + string.Join(", ", choices) + ", not '" + value + "'.",
                nameof(value));
        }

        /// <summary>
        /// Gets whether a jumper is at its factory setting.
        /// </summary>
        /// <param name="name">
        /// The jumper's name.
        /// </param>
        /// <returns>
        /// True when the value is the jumper's default.
        /// </returns>
        public bool IsDefault(string name)
        {
            int index = IndexOf(name);
            return string.Equals(_values[index], _jumpers[index].Default, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Makes a copy that can be changed without changing this set.
        /// </summary>
        /// <returns>
        /// The copy.
        /// </returns>
        public IsaJumperSettings Clone()
        {
            IsaJumperSettings copy = new IsaJumperSettings(_cardType, _jumpers);
            Array.Copy(_values, copy._values, _values.Length);
            return copy;
        }

        // True when the value is one of the jumper's choices.
        private static bool IsChoice(IsaJumperAttribute jumper, string value)
        {
            string[] choices = jumper.GetChoices();
            for (int i = 0; i < choices.Length; i++)
            {
                if (string.Equals(choices[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        // The position of a jumper by name, or an ArgumentException naming the jumpers there are.
        private int IndexOf(string name)
        {
            for (int i = 0; i < _jumpers.Length; i++)
            {
                if (string.Equals(_jumpers[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            string[] names = new string[_jumpers.Length];
            for (int i = 0; i < _jumpers.Length; i++)
            {
                names[i] = _jumpers[i].Name;
            }
            throw new ArgumentException(
                _cardType.Name + " has no jumper '" + name + "'" + (names.Length > 0 ? "; it has " + string.Join(", ", names) + "." : "."),
                nameof(name));
        }
    }
}
