// SPDX-License-Identifier: MIT
using System.Globalization;

namespace Lifium
{
    // English and Turkish live next to each other so no lookup table can go
    // stale. Turkish is the second argument of every call.
    internal static class L
    {
        internal static bool Turkish;

        internal static string T(string english, string turkish)
        {
            return Turkish ? turkish : english;
        }

        internal static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
