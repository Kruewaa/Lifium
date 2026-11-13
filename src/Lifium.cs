// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Lifium")]
[assembly: AssemblyProduct("Lifium")]
[assembly: AssemblyDescription("A keyboard macro and mouse auto clicker for Windows.")]
[assembly: AssemblyCompany("Kruewaa")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Kruewaa")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace Lifium
{
    internal static class Native
    {
        internal const uint Marker = 0x4C494649;
        internal delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
        [StructLayout(LayoutKind.Sequential)] internal struct Keyboard { internal ushort vk, scan; internal uint flags, time; internal UIntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] internal struct Mouse { internal int x, y; internal uint data, flags, time; internal UIntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] internal struct Union { [FieldOffset(0)] internal Keyboard keyboard; [FieldOffset(0)] internal Mouse mouse; }
        [StructLayout(LayoutKind.Sequential)] internal struct Input { internal uint type; internal Union value; }
        [StructLayout(LayoutKind.Sequential)] internal struct HookData { internal uint vk, scan, flags, time; internal UIntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] internal struct Point { internal int x, y; }
        [DllImport("user32.dll", SetLastError = true)] internal static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)] internal static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] internal static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern short VkKeyScanW(char character);
        // Unicode characters that the active layout cannot produce are sent as
        // raw text input, which every normal edit control accepts.
        internal static Input Unicode(char character, bool up)
        {
            return new Input { type = 1, value = new Union { keyboard = new Keyboard {
                scan = character, flags = 4u | (up ? 2u : 0u), extra = (UIntPtr)Marker } } };
        }
    }

    internal sealed class KeySpec
    {
        internal readonly int Vk;
        internal readonly ushort Scan;
        internal readonly bool Extended;
        internal KeySpec(int vk, ushort scan, bool extended) { Vk = vk; Scan = scan; Extended = extended; }
        internal int Identity { get { return Scan | (Extended ? 256 : 0); } }
        internal bool Modifier { get { return Vk >= 0xa0 && Vk <= 0xa5 || Vk == 0x10 || Vk == 0x11 || Vk == 0x12; } }
        internal static KeySpec FromVk(int vk)
        {
            uint scan = Native.MapVirtualKey((uint)vk, 4);
            if (scan == 0 || (scan & 0xff00) == 0xe100) throw new ArgumentException("This key is not supported.");
            bool extended = (scan & 0xff00) == 0xe000 || vk == 0xa3 || vk == 0xa5 || vk == 0x6f || vk == 0x90 || vk >= 0x21 && vk <= 0x28 || vk == 0x2d || vk == 0x2e;
            return new KeySpec(vk, (ushort)(scan & 255), extended);
        }
        internal string Name
        {
            get
            {
                switch (Vk)
                {
                    case 0xa0: return "Left Shift"; case 0xa1: return "Right Shift";
                    case 0xa2: return "Left Ctrl"; case 0xa3: return "Right Ctrl";
                    case 0xa4: return "Left Alt"; case 0xa5: return "Right Alt";
                    case 0x20: return "Space"; case 0x0d: return Extended ? "Numpad Enter" : "Enter";
                    case 0x08: return "Backspace"; case 0x09: return "Tab"; case 0x14: return "Caps Lock";
                    case 0x1b: return "Escape"; case 0x21: return "Page Up"; case 0x22: return "Page Down";
                    case 0x23: return "End"; case 0x24: return "Home";
                    case 0x25: return "Left Arrow"; case 0x26: return "Up Arrow"; case 0x27: return "Right Arrow"; case 0x28: return "Down Arrow";
                    case 0x2d: return "Insert"; case 0x2e: return "Delete";
                    case 0x6a: return "Numpad *"; case 0x6b: return "Numpad +"; case 0x6d: return "Numpad -";
                    case 0x6e: return "Numpad ."; case 0x6f: return "Numpad /";
                    case 0x90: return "Num Lock"; case 0x91: return "Scroll Lock";
                }
                if (Vk >= 0x30 && Vk <= 0x39 || Vk >= 0x41 && Vk <= 0x5a) return ((char)Vk).ToString();
                if (Vk >= 0x70 && Vk <= 0x87) return "F" + (Vk - 0x6f).ToString(CultureInfo.InvariantCulture);
                if (Vk >= 0x60 && Vk <= 0x69) return "Numpad " + (Vk - 0x60).ToString(CultureInfo.InvariantCulture);
                // Keep labels in English even when the Windows display language differs.
                return "Key 0x" + Vk.ToString("X2", CultureInfo.InvariantCulture);
            }
        }
        internal bool Same(KeySpec other) { return other != null && Identity == other.Identity; }
        internal Native.Input Event(bool up)
        {
            return new Native.Input { type = 1, value = new Native.Union { keyboard = new Native.Keyboard {
                scan = Scan, flags = 8u | (Extended ? 1u : 0u) | (up ? 2u : 0u), extra = (UIntPtr)Native.Marker } } };
        }
        internal string Encode() { return Vk + "," + Scan + "," + (Extended ? "1" : "0"); }
        internal static KeySpec Decode(string value)
        {
            string[] parts = value.Split(',');
            if (parts.Length != 3) throw new FormatException();
            int vk = int.Parse(parts[0], CultureInfo.InvariantCulture);
            ushort scan = ushort.Parse(parts[1], CultureInfo.InvariantCulture);
            if (!Supported(vk, scan) || parts[2] != "0" && parts[2] != "1") throw new FormatException();
            return new KeySpec(vk, scan, parts[2] == "1");
        }
        internal static bool Supported(int vk, uint scan)
        {
            return vk >= 8 && vk <= 254 && vk != 0x13 && vk != 0x2c && vk != 0x5b && vk != 0x5c && scan > 0 && scan <= 127;
        }
    }

    internal enum BindingKind { Keyboard, LeftMouse, RightMouse }
    internal sealed class Binding
    {
        internal readonly BindingKind Kind;
        internal readonly KeySpec Key;
        internal Binding(KeySpec key) { Kind = BindingKind.Keyboard; Key = key; }
        internal Binding(BindingKind kind) { Kind = kind; }
        internal bool IsMouse { get { return Kind != BindingKind.Keyboard; } }
        internal bool Modifier { get { return !IsMouse && Key.Modifier; } }
        internal string Name { get { return IsMouse ? Kind == BindingKind.LeftMouse ? "Left click" : "Right click" : Key.Name; } }
        internal bool UsesKey(KeySpec key) { return !IsMouse && Key.Same(key); }
        internal bool Same(Binding other) { return other != null && Kind == other.Kind && (IsMouse || Key.Same(other.Key)); }
        internal Native.Input Event(bool up)
        {
            if (!IsMouse) return Key.Event(up);
            uint flags = Kind == BindingKind.LeftMouse ? (up ? 0x0004u : 0x0002u) : (up ? 0x0010u : 0x0008u);
            return new Native.Input { type = 0, value = new Native.Union { mouse = new Native.Mouse { flags = flags, extra = (UIntPtr)Native.Marker } } };
        }
        internal string Encode() { return IsMouse ? Kind == BindingKind.LeftMouse ? "left" : "right" : "key:" + Key.Encode(); }
        internal static Binding Decode(string value)
        {
            if (value == "none") return null;
            if (value == "left") return new Binding(BindingKind.LeftMouse);
            if (value == "right") return new Binding(BindingKind.RightMouse);
            if (!value.StartsWith("key:", StringComparison.Ordinal)) throw new FormatException();
            return new Binding(KeySpec.Decode(value.Substring(4)));
        }
    }

    internal sealed class InputEngine
    {
        private readonly List<Binding> held = new List<Binding>();
        internal bool HasHeld { get { lock (held) return held.Count != 0; } }
        private static void Send(Native.Input[] inputs)
        {
            if (inputs.Length != 0 && Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.Input))) != inputs.Length)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Input could not be sent. If the target runs as administrator, run Lifium as administrator too.");
        }
        internal void Down(Binding first, Binding second)
        {
            lock (held)
            {
                if (held.Count != 0) return;
                if (first == null) throw new ArgumentException("Choose a first action.");
                var bindings = new List<Binding> { first };
                if (second != null && !first.Same(second)) bindings.Add(second);
                // Press modifiers before the other key or mouse button.
                bindings.Sort(delegate(Binding a, Binding b) { return (a.Modifier ? 0 : 1).CompareTo(b.Modifier ? 0 : 1); });
                held.AddRange(bindings);
                try { Send(bindings.ConvertAll(delegate(Binding binding) { return binding.Event(false); }).ToArray()); }
                catch { ReleaseBestEffort(); throw; }
            }
        }
        internal void Up()
        {
            lock (held)
            {
                if (held.Count == 0) return;
                var events = new List<Native.Input>();
                for (int i = held.Count - 1; i >= 0; --i) events.Add(held[i].Event(true));
                Send(events.ToArray());
                held.Clear();
            }
        }
        internal void ReleaseBestEffort()
        {
            try { Up(); } catch { try { Up(); } catch { } }
        }
    }

    internal static class Program
    {
        private static MainForm form;
        [STAThread] private static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, "Local\\Lifium.v2", out created))
            {
                if (!created) { MessageBox.Show("Lifium is already running. Open its window from the taskbar.", "Lifium"); return; }
                Native.SetProcessDPIAware();
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { if (form != null) form.Stop(); MessageBox.Show(e.Exception.Message, "Lifium"); };
                AppDomain.CurrentDomain.UnhandledException += delegate { if (form != null) form.ReleaseInputs(); };
                Application.ApplicationExit += delegate { if (form != null) form.ReleaseInputs(); };
                form = new MainForm();
                Application.Run(form);
            }
        }
    }
}
