using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SmartPocket
{
    // The hook only recognizes paste; clipboard access and typing run on the UI timer.
    internal sealed class SmartText : IDisposable
    {
        private readonly Settings settings;
        private readonly Timer timer;
        private readonly HookProc callback;
        private IntPtr hook, target;
        private string pending;
        private uint sequence;
        private int position, waitTicks;
        private bool requested, held;
        internal event Action<string> Status;
        internal SmartText(Settings settings)
        {
            this.settings = settings;
            callback = OnKey;
            timer = new Timer { Interval = 15 };
            timer.Tick += Tick;
            hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) { timer.Dispose(); throw new Win32Exception(); }
            timer.Start();
        }
        private static bool Down(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }
        private IntPtr OnKey(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0)
            {
                KeyEvent key = (KeyEvent)Marshal.PtrToStructure(data, typeof(KeyEvent));
                bool down = message == (IntPtr)0x100 || message == (IntPtr)0x104;
                if ((key.flags & 0x10) == 0)
                {
                    if (key.key == 0x56 || key.key == 0x2D)
                    {
                        if (held) { if (!down) held = false; return (IntPtr)1; }
                        bool paste = key.key == 0x56 ? Down(0x11) && !Down(0x10) : Down(0x10) && !Down(0x11);
                        if (down && paste && !Down(0x12) && !Down(0x5B) && !Down(0x5C) && settings.Enabled && settings.SmartText && IsClipboardFormatAvailable(13) && !IsClipboardFormatAvailable(15))
                        {
                            target = GetForegroundWindow(); sequence = GetClipboardSequenceNumber();
                            requested = true; pending = null; position = 0; waitTicks = 0; held = true;
                            return (IntPtr)1;
                        }
                    }
                    if (down && key.key == 0x1B && (requested || pending != null)) { Cancel("Печать остановлена"); return (IntPtr)1; }
                }
            }
            return CallNextHookEx(hook, code, message, data);
        }
        private void Cancel(string status)
        {
            requested = false; pending = null;
            if (Status != null) Status(status);
        }
        private void Tick(object sender, EventArgs args)
        {
            timer.Interval = Math.Max(5, Math.Min(200, settings.TypingIntervalMs));
            if (!requested && pending == null) return;
            if (!settings.Enabled || !settings.SmartText || target != GetForegroundWindow()) { Cancel("Печать остановлена"); return; }
            if (Down(0x11) || Down(0x10) || Down(0x12) || Down(0x5B) || Down(0x5C))
            {
                if (++waitTicks > 330) Cancel("Печать отменена: клавиши не отпущены");
                return;
            }
            if (requested)
            {
                if (sequence != GetClipboardSequenceNumber()) { Cancel("Буфер изменился — повторите Ctrl+V"); return; }
                try { pending = Clipboard.GetText(TextDataFormat.UnicodeText); }
                catch (ExternalException) { if (++waitTicks > 60) Cancel("Буфер занят — повторите Ctrl+V"); return; }
                if (sequence != GetClipboardSequenceNumber()) { Cancel("Буфер изменился — повторите Ctrl+V"); return; }
                requested = false;
                if (Status != null) Status("Печатаю текст · Esc — остановить");
            }
            if (position >= pending.Length) { Cancel("Текст напечатан"); return; }
            char character = pending[position++];
            if (character == '\r' && position < pending.Length && pending[position] == '\n') position++;
            ushort virtualKey = character == '\r' || character == '\n' ? (ushort)13 : character == '\t' ? (ushort)9 : (ushort)0;
            INPUT[] input = MakeKey(character, virtualKey);
            if (virtualKey == 0 && Char.IsHighSurrogate(character) && position < pending.Length && Char.IsLowSurrogate(pending[position]))
            {
                INPUT[] second = MakeKey(pending[position++], 0);
                input = new INPUT[] { input[0], input[1], second[0], second[1] };
            }
            if (SendInput((uint)input.Length, input, Marshal.SizeOf(typeof(INPUT))) != input.Length)
                Cancel("Не удалось напечатать текст в этом окне");
        }
        private static INPUT[] MakeKey(char character, ushort virtualKey)
        {
            uint flags = virtualKey == 0 ? 4u : 0u;
            ushort scan = virtualKey == 0 ? character : (ushort)0;
            return new INPUT[] {
                new INPUT { type = 1, data = new InputUnion { keyboard = new Keyboard { key = virtualKey, scan = scan, flags = flags } } },
                new INPUT { type = 1, data = new InputUnion { keyboard = new Keyboard { key = virtualKey, scan = scan, flags = flags | 2 } } }
            };
        }
        public void Dispose() { timer.Stop(); timer.Dispose(); if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; } }
        private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
        [StructLayout(LayoutKind.Sequential)] private struct KeyEvent { public uint key, scan, flags, time; public UIntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputUnion data; }
        [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public Keyboard keyboard; [FieldOffset(0)] public Mouse mouse; }
        [StructLayout(LayoutKind.Sequential)] private struct Keyboard { public ushort key, scan; public uint flags, time; public UIntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] private struct Mouse { public int x, y; public uint data, flags, time; public UIntPtr extra; }
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int kind, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    }
}
