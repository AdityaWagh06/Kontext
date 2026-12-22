// Everything that talks to Windows: hooks, caret lookup, field lookup, inserting text.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace Kontext
{
    static class Win
    {
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] public struct GUITHREADINFO { public int cbSize, flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public RECT rcCaret; }
        [StructLayout(LayoutKind.Sequential)] public struct KBHOOK { public int vk, scan, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] public struct MSHOOK { public POINT pt; public int data, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit, Size = 40)] public struct INPUT // x64 layout
        {
            [FieldOffset(0)] public int type;
            [FieldOffset(8)] public ushort vk; [FieldOffset(10)] public ushort scan; [FieldOffset(12)] public uint kflags; [FieldOffset(16)] public uint ktime; [FieldOffset(24)] public IntPtr kextra;
            [FieldOffset(8)] public int dx; [FieldOffset(12)] public int dy; [FieldOffset(16)] public uint mdata; [FieldOffset(20)] public uint mflags; [FieldOffset(24)] public uint mtime; [FieldOffset(32)] public IntPtr mextra;
        }
        public delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);

        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr SetFocus(IntPtr h);
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO i);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, StringBuilder buf, int len, uint flags, IntPtr layout);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] i, int size);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        [DllImport("oleacc.dll")] public static extern int AccessibleObjectFromWindow(IntPtr h, uint id, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);

        public static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
        public static readonly int OwnPid = Process.GetCurrentProcess().Id;
        public static int Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return (int)p; }
        public static string Title(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
        public static string ProcessName(IntPtr h) { try { using (var p = Process.GetProcessById(Pid(h))) return p.ProcessName; } catch { return ""; } }
        public static void BlackFrame(IntPtr h)
        {
            int one = 1, black = 0, line = 0x262626;
            DwmSetWindowAttribute(h, 20, ref one, 4); DwmSetWindowAttribute(h, 35, ref black, 4); DwmSetWindowAttribute(h, 34, ref line, 4);
        }

        // The control inside a window that has the keyboard.
        public static IntPtr FocusIn(IntPtr window)
        {
            uint pid; var g = new GUITHREADINFO(); g.cbSize = Marshal.SizeOf(g);
            return GetGUIThreadInfo(GetWindowThreadProcessId(window, out pid), ref g) ? g.hwndFocus : IntPtr.Zero;
        }

        // Some apps come to the front without giving the keyboard back to the text box.
        public static void GiveFocus(IntPtr control)
        {
            uint pid; var other = GetWindowThreadProcessId(control, out pid); var me = GetCurrentThreadId();
            if (AttachThreadInput(me, other, true)) { SetFocus(control); AttachThreadInput(me, other, false); }
        }

        public static void Foreground(IntPtr h)
        {
            if (SetForegroundWindow(h) && GetForegroundWindow() == h) return;
            // Windows refuses background apps; sharing input state with the front window for a moment is the documented way round.
            uint pid; var other = GetWindowThreadProcessId(GetForegroundWindow(), out pid); var me = GetCurrentThreadId();
            AttachThreadInput(me, other, true);
            SetForegroundWindow(h);
            AttachThreadInput(me, other, false);
        }
    }

    // What we can learn about the text field in use.
    class Field
    {
        public string Label = "";
        public bool Password, Known, Editable;
        public System.Windows.Rect Caret = System.Windows.Rect.Empty; // screen pixels

        // Runs off the UI thread with a time limit: a hung app must not hang us.
        public static Field Read(Win.POINT? at, int ms)
        {
            var t = Task.Run(() => Probe(at));
            try { return t.Wait(ms) ? t.Result : new Field(); } catch { return new Field(); }
        }

        static Field Probe(Win.POINT? at)
        {
            var f = new Field();
            try
            {
                AutomationElement el = null;
                if (at != null)
                {
                    el = AutomationElement.FromPoint(new System.Windows.Point(at.Value.X, at.Value.Y));
                    if (!IsEdit(el)) el = null; else f.Editable = true;
                }
                el = el ?? AutomationElement.FocusedElement;
                if (el != null)
                {
                    var c = el.Current;
                    f.Password = c.IsPassword;
                    f.Known = true;
                    if (IsEdit(el)) f.Label = !string.IsNullOrWhiteSpace(c.Name) ? c.Name : !string.IsNullOrWhiteSpace(c.HelpText) ? c.HelpText : c.AutomationId ?? "";
                    f.Caret = FindCaret(el, c.BoundingRectangle);
                }
            }
            catch (Exception) { } // the element can vanish at any time; Known stays false
            return f;
        }

        static bool IsEdit(AutomationElement e)
        {
            var t = e == null ? null : e.Current.ControlType;
            return t == ControlType.Edit || t == ControlType.ComboBox;
        }

        static System.Windows.Rect FindCaret(AutomationElement el, System.Windows.Rect bounds)
        {
            var hwnd = Win.GetForegroundWindow();
            uint pid; var thread = Win.GetWindowThreadProcessId(hwnd, out pid);
            var g = new Win.GUITHREADINFO(); g.cbSize = Marshal.SizeOf(g);
            if (Win.GetGUIThreadInfo(thread, ref g))
            {
                if (g.hwndCaret != IntPtr.Zero && g.rcCaret.B > g.rcCaret.T)
                {
                    var p = new Win.POINT { X = g.rcCaret.L, Y = g.rcCaret.T };
                    Win.ClientToScreen(g.hwndCaret, ref p);
                    return new System.Windows.Rect(p.X, p.Y, 1, g.rcCaret.B - g.rcCaret.T);
                }
                try
                {
                    object o; var iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
                    if (Win.AccessibleObjectFromWindow(g.hwndFocus != IntPtr.Zero ? g.hwndFocus : hwnd, 0xFFFFFFF8, ref iid, out o) == 0)
                    {
                        int x, y, w, h; ((Accessibility.IAccessible)o).accLocation(out x, out y, out w, out h, 0);
                        if (h > 0 && (x != 0 || y != 0)) return new System.Windows.Rect(x, y, 1, h);
                    }
                }
                catch (Exception) { }
            }
            object pattern;
            if (el.TryGetCurrentPattern(TextPattern.Pattern, out pattern))
            {
                var sel = ((TextPattern)pattern).GetSelection();
                if (sel.Length > 0)
                {
                    var r = sel[0].Clone();
                    r.MoveEndpointByUnit(System.Windows.Automation.Text.TextPatternRangeEndpoint.Start, System.Windows.Automation.Text.TextUnit.Character, -1);
                    var rects = r.GetBoundingRectangles();
                    if (rects.Length > 0) { var q = rects[rects.Length - 1]; return new System.Windows.Rect(q.Right, q.Top, 1, q.Height); }
                }
            }
            return IsEdit(el) && !bounds.IsEmpty && bounds.Height < 120 ? new System.Windows.Rect(bounds.X, bounds.Y, 1, bounds.Height) : System.Windows.Rect.Empty;
        }
    }

    static class Insert
    {
        public static readonly IntPtr Tag = new IntPtr(0x4B4E5458); // marks our own keystrokes so the hook ignores them
        static readonly int[] Modifiers = { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C };

        static Win.INPUT Key(int vk, bool up) { return new Win.INPUT { type = 1, vk = (ushort)vk, kflags = up ? 2u : 0u, kextra = Tag }; }
        static Win.INPUT Char(char c, bool up) { return new Win.INPUT { type = 1, scan = c, kflags = up ? 6u : 4u, kextra = Tag }; }
        static bool Send(List<Win.INPUT> i) { return i.Count == 0 || Win.SendInput((uint)i.Count, i.ToArray(), Marshal.SizeOf(typeof(Win.INPUT))) == i.Count; }

        static void ReleaseModifiers()
        {
            var held = Modifiers.Where(Win.Down).ToList();
            if (held.Count == 0) return;
            var i = new List<Win.INPUT>();
            if (held.Any(v => v >= 0xA4)) { i.Add(Key(0xE8, false)); i.Add(Key(0xE8, true)); } // unassigned key: stops a lone Alt/Win from opening a menu
            i.AddRange(held.Select(v => Key(v, true)));
            Send(i);
        }

        // An unassigned key. Having sent the latest input is what lets a process bring its window forward.
        public static void Nudge() { Send(new List<Win.INPUT> { Key(0xE8, false), Key(0xE8, true) }); }

        public static void Click(Win.POINT p)
        {
            Win.SetCursorPos(p.X, p.Y);
            Send(new List<Win.INPUT> { new Win.INPUT { type = 0, mflags = 2, mextra = Tag }, new Win.INPUT { type = 0, mflags = 4, mextra = Tag } });
        }

        // Slow on purpose: Windows 11 Notepad scrambles Unicode keystrokes that arrive in one burst. Used only for fields that
        // block paste, or when the clipboard cannot be used.
        public static async Task<bool> Type(string text, int backspaces)
        {
            ReleaseModifiers();
            if (!Erase(backspaces)) return false;
            foreach (var c in text.Replace("\r", ""))
            {
                // Shift+Enter: a new line that does not send a chat message.
                var i = c == '\n' ? new List<Win.INPUT> { Key(0x10, false), Key(0x0D, false), Key(0x0D, true), Key(0x10, true) } : new List<Win.INPUT> { Char(c, false), Char(c, true) };
                if (!Send(i)) return false;
                await Task.Delay(15);
            }
            return true;
        }

        static bool Erase(int n) { return Send(Enumerable.Range(0, n * 2).Select(k => Key(8, k % 2 == 1)).ToList()); }

        static WF.IDataObject saved; static uint mine;

        public static async Task<bool> Paste(string text, int backspaces)
        {
            var usable = true;
            // A second insert before the first was tidied up must still give back the user's own clipboard, not our text.
            if (mine == 0) try { saved = Snapshot(); } catch (Exception) { usable = false; } // cannot promise to restore it, so do not touch it
            var data = new WF.DataObject();
            data.SetData(WF.DataFormats.UnicodeText, text.Replace("\r", "").Replace("\n", "\r\n"));
            // Keep it out of Win+V history and the cloud clipboard.
            foreach (var f in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
                data.SetData(f, new System.IO.MemoryStream(new byte[4]));
            if (usable) try { WF.Clipboard.SetDataObject(data, true, 10, 30); } catch (Exception) { usable = false; }
            if (!usable) return await Type(text, backspaces);
            var seq = mine = Win.GetClipboardSequenceNumber();
            ReleaseModifiers();
            var ok = Erase(backspaces) && Send(new List<Win.INPUT> { Key(0xA2, false), Key(0x56, false), Key(0x56, true), Key(0xA2, true) });
            Restore(seq);
            return ok;
        }

        static async void Restore(uint seq)
        {
            await Task.Delay(700); // the target app reads the clipboard a moment after Ctrl+V
            if (mine != seq) return; // a newer insert will tidy up
            mine = 0;
            if (Win.GetClipboardSequenceNumber() == seq)
                try { if (saved == null) WF.Clipboard.Clear(); else WF.Clipboard.SetDataObject(saved, true, 10, 30); } catch (Exception) { }
            saved = null;
        }

        static WF.IDataObject Snapshot()
        {
            var now = WF.Clipboard.GetDataObject();
            var formats = now == null ? new string[0] : now.GetFormats(false);
            if (formats.Length == 0) return null;
            var copy = new WF.DataObject(); var kept = 0;
            foreach (var f in formats)
            {
                object v = null;
                try { v = now.GetData(f, false); } catch (Exception) { }
                if (v != null) { copy.SetData(f, false, v); kept++; }
            }
            if (kept == 0) throw new InvalidOperationException("Clipboard content cannot be copied.");
            return copy;
        }
    }

    // Low-level hooks on their own thread, so a busy window never delays typing. The current word lives in one buffer in memory
    // and is cleared at every space, Enter, click or window change. Nothing is written anywhere.
    class Hooks
    {
        public Action<string, IntPtr, int> WordChanged; // word, window, sequence number
        public Action WordEnded;
        public Action<int> Accept;
        public Action<Win.POINT, IntPtr> CtrlRightClick;
        public volatile bool BarVisible, TabAccepts;
        public volatile int Sequence;
        public volatile string[] Excluded = new string[0];
        public volatile string LastApp = "";

        readonly Dispatcher ui;
        Dispatcher loop;
        readonly Win.HookProc kbProc, msProc; // kept in fields so the GC cannot collect them
        IntPtr kb, ms;
        bool watchKeys, watchRight, swallowUp, skipWindow;
        IntPtr window;
        readonly StringBuilder word = new StringBuilder(48);

        public Hooks(Dispatcher ui)
        {
            this.ui = ui; kbProc = Keyboard; msProc = Mouse;
            var ready = new ManualResetEvent(false);
            var t = new Thread(() => { loop = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); }) { IsBackground = true, Priority = ThreadPriority.Highest };
            t.Start(); ready.WaitOne();
        }

        // Switched off means the hook is removed, not ignored.
        public void Configure(bool keys, bool rightClick)
        {
            loop.Invoke(new Action(() =>
            {
                watchKeys = keys; watchRight = rightClick; Clear();
                var mod = Win.GetModuleHandle(null);
                if (keys && kb == IntPtr.Zero) kb = Win.SetWindowsHookEx(13, kbProc, mod, 0);
                if (!keys && kb != IntPtr.Zero) { Win.UnhookWindowsHookEx(kb); kb = IntPtr.Zero; }
                if ((keys || rightClick) && ms == IntPtr.Zero) ms = Win.SetWindowsHookEx(14, msProc, mod, 0);
                if (!keys && !rightClick && ms != IntPtr.Zero) { Win.UnhookWindowsHookEx(ms); ms = IntPtr.Zero; }
            }));
        }

        public void Forget() { loop.BeginInvoke(new Action(Clear)); }

        void Clear()
        {
            Sequence++;
            var had = word.Length > 0 || BarVisible;
            for (var i = 0; i < word.Length; i++) word[i] = '\0';
            word.Length = 0; BarVisible = false;
            if (had) ui.BeginInvoke(WordEnded);
        }

        IntPtr Keyboard(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && ((int)w == 0x100 || (int)w == 0x104))
            {
                var k = (Win.KBHOOK)Marshal.PtrToStructure(l, typeof(Win.KBHOOK));
                if (k.extra != Insert.Tag && OnKey(k)) return (IntPtr)1;
            }
            return Win.CallNextHookEx(kb, code, w, l);
        }

        bool OnKey(Win.KBHOOK k)
        {
            var vk = k.vk;
            if ((vk >= 0xA0 && vk <= 0xA5) || (vk >= 0x10 && vk <= 0x12) || vk == 0x14 || vk == 0xE8) return false; // modifiers alone
            var ctrl = Win.Down(0x11); var alt = Win.Down(0x12); var shift = Win.Down(0x10);
            if (BarVisible)
            {
                var pick = ctrl && !alt && !shift && vk >= 0x31 && vk <= 0x33 ? vk - 0x31 : TabAccepts && vk == 9 && !ctrl && !alt && !shift ? 0 : -1;
                if (pick >= 0) { BarVisible = false; ui.BeginInvoke(Accept, pick); return true; }
                if (vk == 0x1B) { Clear(); return true; }
            }
            var front = Win.GetForegroundWindow();
            if (front != window)
            {
                Clear(); window = front;
                var name = Win.ProcessName(front);
                skipWindow = Win.Pid(front) == Win.OwnPid || Excluded.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
                if (Win.Pid(front) != Win.OwnPid) LastApp = name;
            }
            if (skipWindow) return false;
            if (vk == 8 && !ctrl && !alt) { if (word.Length > 0) { word.Length--; Changed(); } return false; }
            if (ctrl != alt || Win.Down(0x5B) || Win.Down(0x5C)) { Clear(); return false; } // shortcut; Ctrl+Alt together is AltGr
            var c = ToChar(k, shift, ctrl && alt);
            if (c != '\0' && (char.IsLetterOrDigit(c) || (word.Length > 0 && "@._-+/".IndexOf(c) >= 0)) && word.Length < 48) { word.Append(c); Changed(); }
            else Clear();
            return false;
        }

        void Changed()
        {
            BarVisible = false; var seq = ++Sequence;
            if (word.Length < 3) ui.BeginInvoke(WordEnded); else WordChanged(word.ToString(), window, seq);
        }

        static char ToChar(Win.KBHOOK k, bool shift, bool altGr)
        {
            if (k.vk == 0xE7) return (char)k.scan; // text sent as Unicode, e.g. by the touch keyboard
            var state = new byte[256];
            if (shift) state[0x10] = 0x80;
            if (altGr) state[0x11] = state[0x12] = 0x80;
            state[0x14] = (byte)(Win.GetKeyState(0x14) & 1);
            uint pid; var layout = Win.GetKeyboardLayout(Win.GetWindowThreadProcessId(Win.GetForegroundWindow(), out pid));
            var b = new StringBuilder(8);
            return Win.ToUnicodeEx((uint)k.vk, (uint)k.scan, state, b, 8, 4, layout) == 1 ? b[0] : '\0'; // flag 4: leave dead keys alone
        }

        IntPtr Mouse(int code, IntPtr w, IntPtr l)
        {
            var m = (int)w;
            if (code >= 0 && m != 0x200) // ignore plain movement at once
            {
                var h = (Win.MSHOOK)Marshal.PtrToStructure(l, typeof(Win.MSHOOK));
                if (h.extra != Insert.Tag)
                {
                    if (m == 0x204 && watchRight && Win.Down(0x11) && !Win.Down(0x12) && !Win.Down(0x10)) { swallowUp = true; return (IntPtr)1; }
                    if (m == 0x205 && swallowUp) { swallowUp = false; ui.BeginInvoke(CtrlRightClick, h.pt, Win.GetForegroundWindow()); return (IntPtr)1; }
                    if ((m == 0x201 || m == 0x204 || m == 0x20A) && watchKeys && Win.Pid(Win.WindowFromPoint(h.pt)) != Win.OwnPid) Clear();
                }
            }
            return Win.CallNextHookEx(ms, code, w, l);
        }
    }
}
