// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Lifium
{
    // Types plain text with real scan codes so games and chat boxes receive the
    // same events as a physical keyboard. Characters the active layout cannot
    // produce fall back to Unicode input.
    internal static class Typer
    {
        // One word is sent as a single input batch, so a word appears as a whole
        // and the step's interval is the pause between words, not between keys.
        private const int BatchCharacters = 64;

        internal static void Type(string text, CancellationToken token)
        {
            if (string.IsNullOrEmpty(text)) return;
            var batch = new List<Native.Input>(BatchCharacters * 4);
            int pending = 0;
            foreach (char character in text)
            {
                if (token.IsCancellationRequested) return;
                Append(batch, character);
                if (++pending < BatchCharacters) continue;
                SendKeys(batch.ToArray());
                batch.Clear();
                pending = 0;
            }
            if (batch.Count != 0) SendKeys(batch.ToArray());
        }

        private static void Append(List<Native.Input> inputs, char character)
        {
            if (character == '\r' || character == '\n')
            {
                inputs.Add(new KeySpec(0x0d, 0x1c, false).Event(false));
                inputs.Add(new KeySpec(0x0d, 0x1c, false).Event(true));
                return;
            }
            if (character == '\t')
            {
                inputs.Add(new KeySpec(0x09, 0x0f, false).Event(false));
                inputs.Add(new KeySpec(0x09, 0x0f, false).Event(true));
                return;
            }
            short info = Native.VkKeyScanW(character);
            if (info != -1)
            {
                int vk = info & 0xff;
                bool shift = ((info >> 8) & 1) != 0;
                bool altGr = ((info >> 8) & 6) != 0;
                if (!altGr)
                {
                    try
                    {
                        var key = KeySpec.FromVk(vk);
                        if (shift) inputs.Add(new KeySpec(0xa0, 0x2a, false).Event(false));
                        inputs.Add(key.Event(false));
                        inputs.Add(key.Event(true));
                        if (shift) inputs.Add(new KeySpec(0xa0, 0x2a, false).Event(true));
                        return;
                    }
                    catch (ArgumentException) { }
                }
            }
            inputs.Add(Native.Unicode(character, false));
            inputs.Add(Native.Unicode(character, true));
        }

        private static void SendKeys(Native.Input[] inputs)
        {
            if (Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.Input))) != inputs.Length)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Text could not be sent. If the target runs as administrator, run Lifium as administrator too.");
        }
    }
}
