// Windows: hub, insert popup, suggestion bar, tray. XAML is embedded and loaded at start.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using WF = System.Windows.Forms;

[assembly: AssemblyTitle("Kontext")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace Kontext
{
    public class NavItem
    {
        public string Name { get; set; }
        public string Count { get; set; }
        public bool Header { get; set; }
        public bool Warn { get; set; }
        public string Page;
        public string Icon { get { return Icons.For(Name); } }
    }

    class App : Application
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (var mutex = new Mutex(true, "Kontext.SingleInstance", out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Kontext.Show"))
            {
                if (!first) { show.Set(); return; }
                Portable = File.Exists(Path.Combine(Folder, "data", "context.json"));
                DataPath = Portable ? Path.Combine(Folder, "data", "context.json") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Kontext", "context.json");
                new App().Start(show, args.Contains("--tray"));
                GC.KeepAlive(mutex);
            }
        }

        public static readonly string Folder = AppDomain.CurrentDomain.BaseDirectory;
        public Store Store;
        public Suggester Suggester;
        public Hooks Hooks;
        public InsertPopup Popup;
        public Hub Hub;
        SuggestBar bar;
        WF.NotifyIcon tray;
        HwndSource source;
        DateTime dataTime, resumeTime;
        // Portable: a data folder next to the exe wins. An installed copy uses the user's own AppData folder.
        static bool Portable; static string DataPath;
        string ResumePath { get { return !string.IsNullOrEmpty(Store.settings.resumePath) ? Store.settings.resumePath : Portable ? Path.GetFullPath(Path.Combine(Folder, "..", "resume", "main.tex")) : ""; } }
        public bool Fresh { get { return Store.entries.Count == 0; } }

        public static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }
        public static Window LoadWindow(string name) { using (var s = Resource(name)) return (Window)XamlReader.Load(s); }

        void Start(EventWaitHandle show, bool hidden)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            using (var s = Resource("Theme.xaml")) Resources = (ResourceDictionary)XamlReader.Load(s);
            try { Store = Store.Load(DataPath); }
            catch (Exception e)
            {
                MessageBox.Show("Kontext could not read your data file, and has not changed it.\n\n" + DataPath + "\n\n" + e.Message.Split('\n')[0] + "\n\nFix the file, or replace it with context.json.bak from the same folder.", "Kontext", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            DispatcherUnhandledException += (o, e) => { e.Handled = true; Hub.Toast("Something went wrong: " + e.Exception.Message); };
            dataTime = File.GetLastWriteTimeUtc(DataPath);
            LoadResume();
            Hooks = new Hooks(Dispatcher);
            Popup = new InsertPopup(this);
            bar = new SuggestBar(this);
            Hub = new Hub(this);
            Hooks.CtrlRightClick = (p, w) => Popup.Open(w, p);

            var hwnd = new WindowInteropHelper(Hub.Window).EnsureHandle();
            Win.BlackFrame(hwnd);
            source = HwndSource.FromHwnd(hwnd);
            source.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == 0x312) { handled = true; Popup.Open(Win.GetForegroundWindow(), null); }
                return IntPtr.Zero;
            });
            Tray();
            Apply();
            Hub.ShowPage(Fresh ? Hub.HelpPage : "Home");
            if (!hidden || Fresh) Hub.Reveal();
            else if (!HotkeyOk) tray.ShowBalloonTip(5000, "Kontext", "The popup hotkey is taken by another app. Change it in Settings.", WF.ToolTipIcon.Warning);

            LoadWords();
            var wait = new Thread(() => { while (true) { show.WaitOne(); Dispatcher.BeginInvoke(new Action(() => Hub.Reveal())); } }) { IsBackground = true };
            wait.Start();
            Run();
            tray.Dispose();
        }

        // Words to suggest: the notes around a portable copy, or else the user's own entries. Read in the background; kept in memory only.
        public void LoadWords()
        {
            var own = Store.entries.Select(e => e.text ?? "").ToList();
            Task.Run(() =>
            {
                var root = Path.GetFullPath(Path.Combine(Folder, ".."));
                var docs = new List<string>();
                if (Portable && Directory.Exists(Path.Combine(root, "resume")))
                    foreach (var f in Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories).Take(400))
                        try { if (new FileInfo(f).Length < 300000) docs.Add(File.ReadAllText(f)); } catch (IOException) { }
                var s = new Suggester(docs.Count > 0 ? docs : own);
                Dispatcher.BeginInvoke(new Action(() => { s.SetEntries(Store); Suggester = s; }));
            });
        }

        static DateTime Stamp(string path) { return path == "" ? DateTime.MinValue : File.GetLastWriteTimeUtc(path); }
        public void LoadResume()
        {
            try { resumeTime = Stamp(ResumePath); Store.Resume = File.Exists(ResumePath) ? Tex.Blocks(File.ReadAllText(ResumePath)) : new List<Entry>(); }
            catch (IOException) { }
        }

        // Picks up edits made to the data file or the résumé while the app is open.
        public bool Refresh()
        {
            var changed = false;
            if (Stamp(ResumePath) != resumeTime) { LoadResume(); changed = true; }
            var t = File.GetLastWriteTimeUtc(DataPath);
            if (t != dataTime && File.Exists(DataPath))
                try
                {
                    var s = Store.Load(DataPath); s.Resume = Store.Resume; Store = s; dataTime = t; changed = true;
                    Apply();
                }
                catch (Exception e) { Hub.Toast("The data file has an error, so your last good data is still in use: " + e.Message.Split('\n')[0]); }
            return changed;
        }

        public bool Save()
        {
            if (File.Exists(DataPath) && File.GetLastWriteTimeUtc(DataPath) != dataTime)
            {
                Hub.Toast("Not saved: the data file was changed outside Kontext. Switch to another window and back to load it, then try again.");
                return false;
            }
            try { Store.Save(); }
            catch (Exception e) { Hub.Toast("Not saved: " + e.Message); return false; }
            dataTime = File.GetLastWriteTimeUtc(DataPath);
            if (Suggester != null) Suggester.SetEntries(Store);
            return true;
        }

        public bool HotkeyOk;
        public void Apply()
        {
            var s = Store.settings;
            Entry.TexOn = s.latex;
            Hooks.Excluded = s.excluded.ToArray(); Hooks.TabAccepts = s.tabAccepts;
            Hooks.Configure(s.suggestions, s.rightClick);
            if (Suggester != null) Suggester.SetEntries(Store);
            Win.UnregisterHotKey(source.Handle, 1);
            uint mods, vk;
            HotkeyOk = ParseHotkey(s.hotkey, out mods, out vk) && Win.RegisterHotKey(source.Handle, 1, mods | 0x4000, vk);
            toggle.Checked = s.suggestions;
            Hub.SyncSettings();
        }

        public static bool ParseHotkey(string text, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            foreach (var p in (text ?? "").Split('+').Select(x => x.Trim().ToLowerInvariant()))
            {
                if (p == "ctrl") mods |= 2; else if (p == "alt") mods |= 1; else if (p == "shift") mods |= 4; else if (p == "win") mods |= 8;
                else { Key k; if (vk != 0 || !Enum.TryParse(p.Length == 1 && char.IsDigit(p[0]) ? "D" + p : p, true, out k)) return false; vk = (uint)KeyInterop.VirtualKeyFromKey(k); }
            }
            return vk != 0 && (mods & 11) != 0; // needs Ctrl, Alt or Win, or normal typing would trigger it
        }

        WF.ToolStripMenuItem toggle;
        void Tray()
        {
            var menu = new WF.ContextMenuStrip();
            menu.Items.Add("Open Kontext", null, (o, e) => Hub.Reveal());
            toggle = new WF.ToolStripMenuItem("Typing suggestions", null, (o, e) => { Store.settings.suggestions = !Store.settings.suggestions; Save(); Apply(); });
            menu.Items.Add(toggle);
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("Exit", null, (o, e) => Shutdown());
            using (var s = Resource("kontext.ico")) tray = new WF.NotifyIcon { Icon = new System.Drawing.Icon(s, WF.SystemInformation.SmallIconSize), Text = "Kontext", Visible = true, ContextMenuStrip = menu };
            tray.MouseClick += (o, e) => { if (e.Button == WF.MouseButtons.Left) Hub.Reveal(); };
        }

        public void Notify(string text) { tray.ShowBalloonTip(4000, "Kontext", text, WF.ToolTipIcon.Info); }

        public static bool Copy(string text)
        {
            try { WF.Clipboard.SetDataObject(new WF.DataObject(WF.DataFormats.UnicodeText, text.Replace("\r", "").Replace("\n", "\r\n")), true, 10, 30); return true; }
            catch (Exception) { return false; }
        }

        // Puts a window next to a point given in screen pixels, always fully on that screen.
        public static void Place(Window w, double x, double y, double lineTop, double width, double height)
        {
            var area = WF.Screen.FromPoint(new System.Drawing.Point((int)x, (int)y)).WorkingArea;
            var m = HwndSource.FromHwnd(new WindowInteropHelper(w).Handle).CompositionTarget.TransformFromDevice;
            var p = m.Transform(new Point(x, y)); var a = m.Transform(new Point(area.Left, area.Top)); var b = m.Transform(new Point(area.Right, area.Bottom)); var top = m.Transform(new Point(0, lineTop)).Y;
            w.Left = Math.Max(a.X, Math.Min(p.X, b.X - width));
            w.Top = p.Y + 6 + height <= b.Y ? p.Y + 6 : Math.Max(a.Y, top - height - 6);
        }
    }

    // The popup at the cursor: pick a category, pick an entry, it lands in the field you came from.
    class InsertPopup
    {
        const string ForField = "For this field";
        readonly App app; readonly Window win; readonly TextBox query; readonly ListBox cats, items; readonly TextBlock mode, hint, empty;
        IntPtr target, box; Win.POINT? click; List<Entry> suggested = new List<Entry>(); bool latex, busy, opening;

        public InsertPopup(App app)
        {
            this.app = app; win = App.LoadWindow("Popup.xaml");
            query = (TextBox)win.FindName("Query"); cats = (ListBox)win.FindName("Cats"); items = (ListBox)win.FindName("Items");
            mode = (TextBlock)win.FindName("Mode"); hint = (TextBlock)win.FindName("Hint"); empty = (TextBlock)win.FindName("Empty");
            new WindowInteropHelper(win).EnsureHandle();
            win.Deactivated += (o, e) => { if (!busy && !opening) win.Hide(); };
            win.PreviewKeyDown += Key;
            query.TextChanged += (o, e) => { if (win.IsVisible) Fill(); };
            cats.SelectionChanged += (o, e) => { if (query.Text.Length == 0) Show(CatName); };
            items.PreviewMouseLeftButtonUp += (o, e) =>
            {
                var c = ItemsControl.ContainerFromElement(items, (DependencyObject)e.OriginalSource) as ListBoxItem;
                if (c != null) Pick((Entry)c.DataContext, latex, false);
            };
        }

        public async void Open(IntPtr window, Win.POINT? at)
        {
            if (busy || opening) return;
            if (win.IsVisible) { win.Hide(); return; }
            target = window; box = Win.FocusIn(window); click = null;
            app.Hooks.Forget();
            var field = Field.Read(at, 250);
            if (at != null && field.Editable) click = at; // clicked straight on a field: focus it first when inserting
            suggested = Search.ForLabel(app.Store.All.Where(e => Allowed(e)), field.Label);
            latex = Entry.TexOn && Win.Title(window).IndexOf("Overleaf", StringComparison.OrdinalIgnoreCase) >= 0;
            var names = app.Store.categories.Where(c => c.popup && app.Store.In(c.name).Any(e => e.HasText)).Select(c => c.name).ToList();
            if (suggested.Count > 0) names.Insert(0, ForField);
            query.Text = ""; cats.ItemsSource = names.Select(n => new NavItem { Name = n }).ToList();
            cats.SelectedIndex = latex && names.Contains("LaTeX blocks") ? names.IndexOf("LaTeX blocks") : 0;
            Show(CatName);
            var a = app.Store.Active;
            hint.Text = a == null ? "Enter inserts.  Shift+Enter types it, for fields that block paste." : "Enter inserts.  Templates use " + a.company + (string.IsNullOrEmpty(a.role) ? "" : ", " + a.role) + ".";
            SetMode(); mode.Visibility = Entry.TexOn ? Visibility.Visible : Visibility.Collapsed;
            ((TextBlock)win.FindName("Target")).Text = Win.ProcessName(window) + (field.Label == "" ? "" : ":  " + field.Label);

            Win.POINT p; Win.GetCursorPos(out p);
            if (at != null) App.Place(win, at.Value.X, at.Value.Y, at.Value.Y, win.Width, win.Height);
            else if (!field.Caret.IsEmpty) App.Place(win, field.Caret.X, field.Caret.Bottom, field.Caret.Top, win.Width, win.Height);
            else App.Place(win, p.X, p.Y, p.Y, win.Width, win.Height);
            Motion.Enter((FrameworkElement)win.FindName("Root"), 110, 8);
            opening = true;
            try
            {
                var me = new WindowInteropHelper(win).Handle;
                win.Show();
                // After a mouse click Windows may refuse the first try, and focus can bounce once. Ask again until it settles.
                for (var i = 0; i < 8; i++)
                {
                    if (Win.GetForegroundWindow() != me) { Insert.Nudge(); Win.Foreground(me); }
                    Keyboard.Focus(query);
                    await Task.Delay(25);
                    if (i > 1 && Win.GetForegroundWindow() == me) break;
                }
            }
            finally { opening = false; }
        }

        bool Allowed(Entry e) { return e.HasText && app.Store.categories.Any(c => c.popup && c.name == e.category); }
        string CatName { get { var n = cats.SelectedItem as NavItem; return n == null ? null : n.Name; } }
        void SetMode() { mode.Text = latex ? "LaTeX  (Ctrl+L: plain text)" : "Plain text  (Ctrl+L: LaTeX)"; }

        void Fill()
        {
            if (query.Text.Trim().Length == 0) { cats.Opacity = 1; Show(CatName); return; }
            cats.Opacity = .35;
            List(Search.Find(app.Store.All.Where(Allowed), query.Text, 40));
        }

        void Show(string category) { if (category != null) List(category == ForField ? suggested : app.Store.In(category).Where(e => e.HasText).ToList()); }

        void List(List<Entry> list)
        {
            items.ItemsSource = list; items.SelectedIndex = list.Count > 0 ? 0 : -1;
            if (list.Count > 0) items.ScrollIntoView(list[0]);
            empty.Visibility = list.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        static void Move(ListBox l, int by)
        {
            if (l.Items.Count == 0) return;
            l.SelectedIndex = (l.SelectedIndex + by + l.Items.Count) % l.Items.Count; l.ScrollIntoView(l.SelectedItem);
        }

        void Key(object o, KeyEventArgs e)
        {
            var blank = query.Text.Length == 0; e.Handled = true;
            if (e.Key == System.Windows.Input.Key.Escape) win.Hide();
            else if (e.Key == System.Windows.Input.Key.Down) Move(items, 1);
            else if (e.Key == System.Windows.Input.Key.Up) Move(items, -1);
            else if (e.Key == System.Windows.Input.Key.Tab && blank) Move(cats, Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1);
            else if (e.Key == System.Windows.Input.Key.Right && blank) Move(cats, 1);
            else if (e.Key == System.Windows.Input.Key.Left && blank) Move(cats, -1);
            else if (e.Key == System.Windows.Input.Key.L && Entry.TexOn && Keyboard.Modifiers == ModifierKeys.Control) { latex = !latex; SetMode(); }
            else if (e.Key == System.Windows.Input.Key.Enter) { if (items.SelectedItem != null) Pick((Entry)items.SelectedItem, latex, Keyboard.Modifiers == ModifierKeys.Shift); }
            else e.Handled = false;
        }

        async void Pick(Entry e, bool asTex, bool typeIt)
        {
            busy = true;
            try
            {
                var text = app.Store.Fill(e.Value(asTex));
                Win.Foreground(target); // while we are still in front, Windows lets us hand focus back
                win.Hide();
                for (var i = 0; i < 25 && Win.GetForegroundWindow() != target; i++) await Task.Delay(20);
                if (Win.GetForegroundWindow() != target)
                {
                    App.Copy(text); app.Notify("Could not return to that window. The text is on your clipboard: press Ctrl+V.");
                    return;
                }
                if (box != IntPtr.Zero)
                {
                    for (var i = 0; i < 10 && Win.FocusIn(target) != box; i++) await Task.Delay(20);
                    if (Win.FocusIn(target) != box) Win.GiveFocus(box);
                }
                await Task.Delay(60);
                if (click != null) { Insert.Click(click.Value); await Task.Delay(80); }
                var ok = typeIt ? await Insert.Type(text, 0) : await Insert.Paste(text, 0);
                if (!ok) app.Notify("Windows blocked typing into that app. Apps running as administrator do not accept input from Kontext.");
            }
            finally { busy = false; }
        }
    }

    // The strip under the caret. It never takes focus.
    class SuggestBar
    {
        readonly App app; readonly Window win; readonly ItemsControl list; readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly object gate = new object(); string word; IntPtr window; int seq;
        List<Suggestion> shown = new List<Suggestion>();

        public SuggestBar(App app)
        {
            this.app = app; win = App.LoadWindow("Bar.xaml"); list = (ItemsControl)win.FindName("Items");
            var h = new WindowInteropHelper(win).EnsureHandle();
            Win.SetWindowLong(h, -20, Win.GetWindowLong(h, -20) | 0x08000000 | 0x80); // no-activate, tool window
            list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((o, e) => Accept(shown.IndexOf((Suggestion)((FrameworkElement)e.OriginalSource).DataContext))));
            app.Hooks.WordChanged = (w, hw, s) => { lock (gate) { word = w; window = hw; seq = s; } wake.Set(); };
            app.Hooks.WordEnded = Hide;
            app.Hooks.Accept = Accept;
            new Thread(Work) { IsBackground = true }.Start();
        }

        void Hide() { shown = new List<Suggestion>(); if (win.IsVisible) win.Hide(); }

        void Work()
        {
            while (true)
            {
                wake.WaitOne();
                string w; int s; lock (gate) { w = word; word = null; s = seq; }
                var source = app.Suggester;
                if (w == null || source == null || s != app.Hooks.Sequence) continue;
                var found = source.Match(w, 3);
                if (found.Count == 0) { app.Dispatcher.BeginInvoke(new Action(() => { if (s == app.Hooks.Sequence) Hide(); })); continue; }
                // Checked for every word, because pages move focus by script. If the field cannot be read, nothing is shown.
                var f = Field.Read(null, 400);
                if (f.Password) { app.Hooks.Forget(); continue; }
                app.Dispatcher.BeginInvoke(new Action(() => { if (f.Known && !f.Caret.IsEmpty) Show(found, f, s); else Hide(); }));
            }
        }

        void Show(List<Suggestion> found, Field f, int s)
        {
            if (s != app.Hooks.Sequence) return; // another key was pressed meanwhile
            for (var i = 0; i < found.Count; i++) found[i].Key = "Ctrl " + (i + 1);
            shown = found; list.ItemsSource = found;
            win.UpdateLayout();
            if (!win.IsVisible) { win.Left = -9999; win.Top = -9999; win.Show(); }
            win.UpdateLayout();
            App.Place(win, f.Caret.X, f.Caret.Bottom, f.Caret.Top, win.ActualWidth, win.ActualHeight);
            app.Hooks.BarVisible = true;
        }

        async void Accept(int i)
        {
            if (i < 0 || i >= shown.Count) return;
            var s = shown[i]; Hide(); app.Hooks.Forget();
            if (!await Insert.Paste(s.Text, s.Backspaces)) app.Notify("Windows blocked typing into that app.");
        }
    }

    class Hub
    {
        readonly App app; public readonly Window Window; readonly ListBox nav; readonly TextBox find;
        readonly string[] pages = { "PageHome", "PageCards", "PageApps", "PageJob", "PageSettings", "PageHelp", "PageStories", "PageStory", "PageProof" };
        public const string HelpPage = "How to use";
        const string NeedsPage = "Needs you";
        static readonly string[] Statuses = { "To research", "Preparing", "Applied", "Interview", "Offer", "Rejected", "Closed" };
        string page = "Home"; Entry editing; bool syncing; readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };

        T Get<T>(string name) { return (T)Window.FindName(name); }
        void On(string name, Action act) { Get<Button>(name).Click += (o, e) => act(); }

        public Hub(App app)
        {
            this.app = app; Window = App.LoadWindow("Hub.xaml");
            using (var s = App.Resource("kontext.ico")) Window.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            Window.Width = Math.Min(Window.Width, SystemParameters.WorkArea.Width - 40); Window.Height = Math.Min(Window.Height, SystemParameters.WorkArea.Height - 40);
            nav = Get<ListBox>("Nav"); find = Get<TextBox>("Find");
            Window.Closing += (o, e) => { e.Cancel = true; Window.Hide(); if (!told) { told = true; app.Notify("Kontext keeps running here. Right-click the icon to exit."); } };
            Window.Activated += (o, e) => { if (Get<Border>("Editor").Visibility != Visibility.Visible && app.Refresh()) ShowPage(page); LastAppNote(); };
            Window.PreviewKeyDown += (o, e) =>
            {
                if ((e.Key == Key.F || e.Key == Key.K) && Keyboard.Modifiers == ModifierKeys.Control) { find.Focus(); find.SelectAll(); e.Handled = true; }
                if (e.Key == Key.Escape) { if (Get<Border>("Editor").Visibility == Visibility.Visible) CloseEditor(); else if (find.Text != "") find.Text = ""; else if (nav.SelectedItem == null) Back(); }
            };
            nav.SelectionChanged += (o, e) => { var n = nav.SelectedItem as NavItem; if (n != null && !syncing) { find.Text = ""; ShowPage(n.Page); } };
            find.TextChanged += (o, e) => { if (find.Text.Trim().Length > 0) ShowSearch(); else ShowPage(page); };
            Window.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(RowButton));
            toastTimer.Tick += (o, e) => { toastTimer.Stop(); Get<Border>("Toast").Visibility = Visibility.Collapsed; };

            On("Add", () => Edit(null)); On("StoriesAdd", () => Edit(null)); On("EdCancel", CloseEditor); On("EdSave", SaveEntry); On("EdDelete", DeleteEntry);
            Get<TextBox>("Job").TextChanged += (o, e) => CheckJob();
            On("SetSave", FinishSetUp);
            BuildApps(); BuildSettings();
        }
        bool told;

        public void Reveal() { Window.Show(); if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal; Window.Activate(); Win.Foreground(new WindowInteropHelper(Window).Handle); }

        public void Toast(string text)
        {
            Get<TextBlock>("ToastText").Text = text; Get<Border>("Toast").Visibility = Visibility.Visible; Motion.Enter(Get<Border>("Toast"), 160, 14);
            toastTimer.Interval = TimeSpan.FromSeconds(text.Length > 60 ? 7 : 2.2); toastTimer.Stop(); toastTimer.Start();
        }

        void Only(string name) { foreach (var p in pages) Get<FrameworkElement>(p).Visibility = p == name ? Visibility.Visible : Visibility.Collapsed; }
        void Enter(string p) { Motion.Enter(Get<FrameworkElement>(p), 170, 10); }

        void BuildNav()
        {
            var s = app.Store; var needs = s.entries.Count(e => e.NeedsYou);
            var list = new List<NavItem> { new NavItem { Name = "Home", Page = "Home" }, new NavItem { Name = NeedsPage, Page = NeedsPage, Count = needs.ToString(), Warn = needs > 0 },
                new NavItem { Name = "Applications", Page = "Applications", Count = s.applications.Count.ToString() }, new NavItem { Name = "Job check", Page = "Job check" }, new NavItem { Name = "Prove it", Page = "Prove it" }, new NavItem { Name = "Settings", Page = "Settings" }, new NavItem { Name = HelpPage, Page = HelpPage } };
            foreach (var g in s.categories.GroupBy(c => c.group))
            {
                list.Add(new NavItem { Name = g.Key, Header = true });
                foreach (var c in g) list.Add(new NavItem { Name = c.name, Page = "cat:" + c.name, Count = s.In(c.name).Count().ToString() });
            }
            syncing = true;
            nav.ItemsSource = list; nav.SelectedItem = list.FirstOrDefault(n => n.Page == page);
            syncing = false;
        }

        public void ShowPage(string p)
        {
            var moved = page != p; page = p; BuildNav();
            var s = app.Store;
            if (p == "Home") { Home(); Only("PageHome"); }
            else if (p == "Applications") { ShowApps(); Only("PageApps"); }
            else if (p == "Job check") { CheckJob(); Only("PageJob"); }
            else if (p == "Settings") Only("PageSettings");
            else if (p == HelpPage) Help();
            else if (p == "Prove it") ShowProof();
            else if (p == NeedsPage) Cards(NeedsPage, "Values that are still missing or need checking.", s.entries.Where(e => e.NeedsYou));
            else
            {
                var name = p.Substring(4);
                if (s.In(name).Any(e => !string.IsNullOrWhiteSpace(e.story))) { Stories(name); if (moved) Enter("PageStories"); return; }
                Cards(name, name == Store.ResumeCategory ? "Read live from your résumé file. Copy gives plain text; LaTeX gives the original source. If you edit in Overleaf, update that file to match." : name == "LaTeX blocks" ? "Ready to paste into Overleaf." : name == "Cover letter" || name == "Messages" ? "{company} and {role} come from the application marked “Use in templates”." : "", s.In(name));
            }
            if (moved) Enter(pages.First(x => Get<FrameworkElement>(x).Visibility == Visibility.Visible));
        }

        // On a detail page nothing is selected, so a click on the menu item leads back.
        void Leave() { syncing = true; nav.SelectedItem = null; syncing = false; }
        void Back() { ShowPage(page); }

        // ---- revision notes
        static readonly Random random = new Random();
        Brush Res(string name) { return (Brush)Application.Current.Resources[name]; }
        TextBlock Words(string text, double size, string brush, double top) { return new TextBlock { Text = text, FontSize = size, Foreground = Res(brush), TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.55, Margin = new Thickness(0, top, 0, 0) }; }
        Button Act(string text, string style, Action act)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
            if (style != null) b.Style = (Style)Application.Current.Resources[style];
            b.Click += (o, e) => act(); return b;
        }
        static Glow Card(UIElement child, string fill) { return new Glow { Fill = (Brush)new BrushConverter().ConvertFromString(fill), Radius = 14, Child = child }; }

        void Stories(string category)
        {
            var all = app.Store.In(category).ToList(); var told = all.Where(e => !string.IsNullOrWhiteSpace(e.story)).ToList(); var rest = all.Except(told).ToList();
            Get<TextBlock>("StoriesTitle").Text = category;
            var quiz = Get<Border>("StoriesQuiz"); quiz.Child = QuizCard(Story.Questions(told), false);
            quiz.Visibility = quiz.Child == null ? Visibility.Collapsed : Visibility.Visible;
            var list = Get<ItemsControl>("Stories"); list.Items.Clear();
            foreach (var x in told)
            {
                var e = x; var p = new StackPanel();
                p.Children.Add(new TextBlock { Text = e.title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                var line = Story.Part(e, "In one line"); p.Children.Add(Words(line == "" ? e.OneLine : line, 13.5, "Dim", 6));
                var foot = string.Join("   ", Story.Parse(Story.Part(e, "Facts")).SelectMany(s => s.Lines).Take(2).Select(f => f.Substring(f.IndexOf(':') + 1).Trim()));
                if (foot != "") p.Children.Add(Words(foot, 12, "Accent", 10));
                var b = new Button { Content = p, Style = (Style)Application.Current.Resources["Tile"], Padding = new Thickness(18, 16, 18, 16), VerticalContentAlignment = VerticalAlignment.Top };
                System.Windows.Automation.AutomationProperties.SetName(b, e.title);
                b.Click += (o, a) => OpenStory(e); list.Items.Add(b);
            }
            Get<TextBlock>("StoriesRest").Visibility = rest.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<ItemsControl>("StoriesRows").ItemsSource = rest;
            Get<ScrollViewer>("PageStories").ScrollToTop(); Only("PageStories");
        }

        // One question at a time, answer hidden until asked for.
        UIElement QuizCard(List<Quiz> questions, bool home)
        {
            if (questions.Count == 0) return null;
            var deck = questions.OrderBy(q => random.Next()).ToList(); var at = 0;
            var from = Words("", 12.5, "Accent", 0); var ask = Words("", home ? 25 : 21, "Ink", 8); ask.FontWeight = FontWeights.SemiBold; ask.LineHeight = home ? 33 : 29; ask.FontFamily = (FontFamily)Application.Current.Resources["Display"];
            var answer = Words("", 15, "Ink", 12); var bar = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
            Button reveal = null; Action show = () => { from.Text = "Can you answer this?   " + deck[at].From.title; ask.Text = deck[at].Question; answer.Text = "Say your answer out loud first, then check."; answer.Foreground = Res("Dim"); reveal.Visibility = Visibility.Visible; };
            reveal = Act("Show answer", "Primary", () => { answer.Text = deck[at].Answer == "" ? "No answer written yet. Open the notes and add yours." : deck[at].Answer; answer.Foreground = Res("Ink"); reveal.Visibility = Visibility.Collapsed; Motion.Enter(answer, 180, 8); });
            bar.Children.Add(reveal); bar.Children.Add(Act("Next question", null, () => { at = (at + 1) % deck.Count; show(); Motion.Enter(ask, 160, 8); })); bar.Children.Add(Act("Open notes", "Quiet", () => { if (home) page = "cat:" + deck[at].From.category; OpenStory(deck[at].From); }));
            show();
            var p = new DockPanel { Margin = new Thickness(24, 20, 24, 20), LastChildFill = false };
            foreach (var x in new UIElement[] { from, ask, answer }) { DockPanel.SetDock(x, Dock.Top); p.Children.Add(x); }
            DockPanel.SetDock(bar, Dock.Bottom); p.Children.Add(bar);
            var g = Card(p, "#050505"); g.Radius = 18;
            g.Fill = new RadialGradientBrush(Color.FromRgb(0x0C, 0x2E, 0x31), Color.FromRgb(5, 5, 5)) { Center = new Point(1, 0), GradientOrigin = new Point(1, 0), RadiusX = .85, RadiusY = 1.25 };
            return g;
        }

        void OpenStory(Entry e)
        {
            var body = Get<StackPanel>("StoryBody"); body.Children.Clear();
            var back = Act("‹  " + e.category, "Quiet", Back); back.HorizontalAlignment = HorizontalAlignment.Left; back.Margin = new Thickness(-9, 0, 0, 6); body.Children.Add(back);
            body.Children.Add(new TextBlock { Text = e.title, Style = (Style)Window.Resources["H1"], FontSize = 32, TextWrapping = TextWrapping.Wrap });
            var say = Story.Part(e, "Say it in 30 seconds"); var link = System.Text.RegularExpressions.Regex.Match(e.Shown, @"https?://\S+").Value;
            var acts = new WrapPanel { Margin = new Thickness(0, 14, 0, 4) };
            if (say != "") acts.Children.Add(Act("Copy the 30-second answer", null, () => Toast(App.Copy(say) ? "Copied" : "The clipboard is busy. Try again.")));
            if (link != "") acts.Children.Add(Act("Open on the web", null, () => OpenLink(link)));
            acts.Children.Add(Act("Edit notes", "Quiet", () => Edit(e)));
            foreach (var s in Story.Parse(e.story))
            {
                if (s.Head == "In one line") { body.Children.Add(Words(s.Text, 17, "Dim", 4)); body.Children.Add(acts); acts = null; continue; }
                if (s.Head == "Facts")
                {
                    var chips = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
                    foreach (var f in s.Lines) chips.Children.Add(new Border { BorderBrush = Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(0, 0, 8, 8), Child = new TextBlock { Text = f, FontSize = 12.5, Foreground = Res("Dim") } });
                    body.Children.Add(chips); continue;
                }
                var warn = s.Head == "Be honest about"; var star = s.Head == "Say it in 30 seconds"; var p = new StackPanel { Margin = new Thickness(22, 17, 22, 19) };
                p.Children.Add(new TextBlock { Text = s.Head, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res(warn ? "Warn" : star ? "Accent" : "Ink"), TextWrapping = TextWrapping.Wrap });
                TextBlock hidden = null;
                foreach (var l in s.Lines)
                {
                    if (l.StartsWith("Q:"))
                    {
                        var a = hidden = Words("", 14.5, "Dim", 2); a.Visibility = Visibility.Collapsed; a.Margin = new Thickness(10, 0, 0, 8);
                        var q = new Button { Content = new TextBlock { Text = l.Substring(2).Trim(), TextWrapping = TextWrapping.Wrap, FontSize = 14.5, Foreground = Res("Ink") }, Style = (Style)Application.Current.Resources["Quiet"], HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 7, 0, 0), ToolTip = "Show or hide the answer" };
                        q.Click += (o, x) => a.Visibility = a.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                        System.Windows.Automation.AutomationProperties.SetName(q, l.Substring(2).Trim());
                        p.Children.Add(q); p.Children.Add(a);
                    }
                    else if (l.StartsWith("A:") && hidden != null) hidden.Text = (hidden.Text + " " + l.Substring(2).Trim()).Trim();
                    else p.Children.Add(Line(l, star, s.Head == "Words to know"));
                }
                if (s.Lines.Any(l => l.StartsWith("Q:"))) p.Children.Insert(1, Words("Answer each one first, then click it to check.", 12.5, "Dim", 2));
                var card = Card(p, star ? "#071B1D" : "#070707"); card.Margin = new Thickness(0, 12, 0, 0); body.Children.Add(card);
            }
            if (acts != null) body.Children.Insert(2, acts);
            Get<ScrollViewer>("PageStory").ScrollToTop(); Only("PageStory"); Enter("PageStory"); Leave();
        }

        UIElement Line(string l, bool big, bool term)
        {
            var t = Words("", big ? 16.5 : 14.5, "Ink", 7); var at = l.IndexOf(':');
            if (term && at > 0) { t.Inlines.Add(new Run(l.Substring(0, at)) { Foreground = Res("Accent") }); t.Inlines.Add(new Run("   " + l.Substring(at + 1).Trim()) { Foreground = Res("Dim") }); return t; }
            if (!l.StartsWith("- ")) { t.Text = l; return t; }
            var d = new DockPanel(); t.Text = l.Substring(2); var dot = Words("•", 14.5, "Accent", 7); dot.Width = 18; d.Children.Add(dot); d.Children.Add(t); return d;
        }

        void Cards(string title, string note, IEnumerable<Entry> list)
        {
            Get<TextBlock>("CardsTitle").Text = title;
            var n = Get<TextBlock>("CardsNote"); n.Text = note; n.Visibility = note == "" ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("Add").Visibility = title == Store.ResumeCategory ? Visibility.Collapsed : Visibility.Visible;
            Get<ItemsControl>("Cards").ItemsSource = list.ToList();
            Get<ScrollViewer>("CardsScroll").ScrollToTop(); Only("PageCards");
        }

        void ShowSearch()
        {
            var r = Search.Find(app.Store.All, find.Text, 60);
            Cards(r.Count == 0 ? "Nothing found" : r.Count + (r.Count == 1 ? " result" : " results"), r.Count == 0 ? "Try one word, such as “phone” or “docker”." : "", r);
        }

        void Help()
        {
            Get<TextBlock>("HelpKey").Text = app.Store.settings.hotkey.Replace("+", " + ");
            Get<TextBlock>("HelpTitle").Text = app.Fresh ? "Welcome to Kontext" : "How to use Kontext";
            Get<FrameworkElement>("SetUp").Visibility = app.Fresh ? Visibility.Visible : Visibility.Collapsed;
            Get<FrameworkElement>("HowTo").Visibility = app.Fresh ? Visibility.Collapsed : Visibility.Visible;
            Only("PageHelp");
        }

        void FinishSetUp()
        {
            Func<string, string> t = n => Get<TextBox>(n).Text.Trim();
            var err = Get<TextBlock>("SetError"); err.Text = "";
            if (t("SetName") == "") { err.Text = "Please enter your name. You can skip everything else."; Get<TextBox>("SetName").Focus(); return; }
            foreach (var n in new[] { "SetName", "SetEmail", "SetPhone", "SetCity", "SetLinkedIn", "SetSite", "SetBio" })
            {
                var no = Guard.Refuse("", t(n)); if (no != null) { err.Text = no + " Kontext does not store those."; Get<TextBox>(n).Focus(); return; }
            }
            var before = app.Store.entries.ToList();
            app.Store.SetUp(t("SetName"), t("SetEmail"), t("SetPhone"), t("SetCity"), t("SetLinkedIn"), t("SetSite"), t("SetBio"));
            if (!app.Save()) { app.Store.entries = before; err.Text = "Could not save. See the message at the bottom."; return; }
            app.LoadWords(); ShowPage(HelpPage); Toast("Saved. Now try it once below.");
            Window.Dispatcher.BeginInvoke(new Action(() => Get<TextBox>("Practice").Focus()), DispatcherPriority.Input);
        }

        void ShowProof()
        {
            var proof = JobCheck.Proof(app.Store);
            Get<TextBlock>("ProofNote").Text = proof.Count > 0 ? "Each skill you claim, checked against your projects, jobs, papers and open source. Click one to see the work." : "Add your skills and your projects first. Then this page shows which work backs which skill.";
            var groups = new[] {
                new { Head = "Get ready for these", Note = "You claim them, but no finished work names them.", Skills = proof.Where(p => p.Claimed && p.Done.Count == 0).ToList() },
                new { Head = "Well proven", Note = "Two or more finished pieces of work. Lead with these.", Skills = proof.Where(p => p.Claimed && p.Done.Count > 1).OrderByDescending(p => p.Done.Count).ToList() },
                new { Head = "One example", Note = "Know this one well: it is all you can point to.", Skills = proof.Where(p => p.Claimed && p.Done.Count == 1).ToList() },
                new { Head = "Used, but not in your skills", Note = "Your work names them. Add the ones you can talk about.", Skills = proof.Where(p => !p.Claimed).OrderByDescending(p => p.Done.Count).ToList() } };
            Get<ItemsControl>("Proof").ItemsSource = groups.Where(g => g.Skills.Count > 0).ToList();
            Only("PageProof");
        }

        // ---- home
        void Home()
        {
            var s = app.Store; var hour = DateTime.Now.Hour;
            var name = (s.entries.Where(e => e.title == "First name" && e.HasText).Concat(s.entries.Where(e => e.title == "Full name" && e.HasText)).Select(e => e.text).FirstOrDefault() ?? "").Trim().Split(' ')[0];
            Get<TextBlock>("Today").Text = DateTime.Now.ToString("dddd, d MMMM", System.Globalization.CultureInfo.InvariantCulture);
            Get<TextBlock>("Who").Text = (hour < 5 ? "Working late" : hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening") + (name == "" ? "" : ", " + name);

            Get<Border>("HomeQuiz").Child = QuizCard(Story.Questions(s.entries), true)
                ?? Tell("Practise here", "Write revision notes for a project, with questions they may ask. Kontext then asks you one each time you come back.", null, "Open Projects", () => Go("cat:Projects"));

            var dates = s.dates.Select(d => { DateTime t; return new { d.label, ok = DateTime.TryParse(d.date, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t), t }; }).Where(d => d.ok && d.t >= DateTime.Today).OrderBy(d => d.t).ToList();
            var ring = Get<WeekRing>("Ring"); var under = Get<StackPanel>("Dates2"); under.Children.Clear();
            ring.Visibility = dates.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (dates.Count > 0)
            {
                var main = dates.Last(); ring.Set((int)(main.t - DateTime.Today).TotalDays); // the last date is the goal, the others are stops on the way
                under.Children.Add(Middle(Words(main.label, 14, "Ink", 0)));
                foreach (var d in dates.Take(dates.Count - 1).Take(2)) under.Children.Add(Middle(Words(d.label + ": " + (int)(d.t - DateTime.Today).TotalDays + " days", 12.5, "Dim", 1)));
            }
            else { under.Children.Add(Words("Counting down to something?", 15, "Ink", 0)); under.Children.Add(Words("Add a date in Settings and it shows here.", 13, "Dim", 4)); under.Children.Add(Act("Open Settings", null, () => Go("Settings"))); }

            var bento = Get<ItemsControl>("Bento"); bento.Items.Clear();
            var proof = JobCheck.Proof(s).Where(p => p.Claimed).ToList(); int strong = proof.Count(p => p.Done.Count > 1), one = proof.Count(p => p.Done.Count == 1), none = proof.Count - strong - one;
            if (proof.Count > 0)
            {
                var p = new StackPanel(); p.Children.Add(Bar(new[] { strong, one, none }, new[] { "#5CE1E6", "#2A7F83", "#FFB454" }));
                p.Children.Add(Words(strong + " well proven,  " + one + " with one example,  " + none + " with no finished work", 13, "Dim", 10));
                if (none > 0) p.Children.Add(Words("Get ready for: " + string.Join(", ", proof.Where(x => x.Done.Count == 0).Take(6).Select(x => x.Skill)), 13.5, "Ink", 6));
                bento.Items.Add(Tell("Skills you can prove", null, p, "See each skill", () => Go("Prove it"), strong + one + " of " + proof.Count));
            }
            else bento.Items.Add(Tell("Skills you can prove", "Add your skills and projects. Kontext shows which work backs which skill.", null, "Add skills", () => Go("cat:Skills")));

            var open = s.applications.Where(a => a.status != "Rejected" && a.status != "Closed").ToList();
            var jobs = new StackPanel();
            foreach (var a in open.OrderByDescending(a => a.active).ThenByDescending(a => Array.IndexOf(Statuses, a.status)).Take(3))
                jobs.Children.Add(Pair(string.IsNullOrWhiteSpace(a.company) ? "No company yet" : a.company, string.IsNullOrWhiteSpace(a.next) ? a.status : a.next));
            bento.Items.Add(Tell("Applications", open.Count == 0 ? "Nothing here yet. Add the first company you like." : open.All(a => a.status == "To research") ? "None sent yet. Pick one and write its next step." : null, jobs, "Open applications", () => Go("Applications"), open.Count == 0 ? null : open.Count.ToString()));

            var stories = s.entries.Where(e => !string.IsNullOrWhiteSpace(e.story)).ToList(); var merged = s.In("Open source").Sum(e => PrCount(e.title));
            if (stories.Count > 0)
            {
                var p = new StackPanel { Margin = new Thickness(-9, 2, 0, 0) };
                foreach (var x in stories.OrderBy(e => random.Next()).Take(3))
                {
                    var e = x; var b = Act("", "Quiet", () => { page = "cat:" + e.category; OpenStory(e); }); b.Content = Pair(e.title, Story.Part(e, "In one line")); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Margin = new Thickness(0);
                    System.Windows.Automation.AutomationProperties.SetName(b, e.title); p.Children.Add(b);
                }
                bento.Items.Add(Tell("Revise in two minutes", null, p, "See all", () => Go("cat:" + stories[0].category), merged > 0 ? merged + " merged PRs" : null));
            }

            var needs = s.entries.Where(e => e.NeedsYou).OrderBy(e => e.status == "check" ? 0 : 1).ToList(); var todo = new StackPanel();
            foreach (var e in needs.Take(3)) todo.Children.Add(Pair(e.title, e.status == "fill" ? "Fill in" : string.IsNullOrWhiteSpace(e.note) ? "Check" : e.note));
            bento.Items.Add(Tell("Needs you", needs.Count == 0 ? "Everything is filled in." : null, todo, needs.Count == 0 ? null : "Fix them", () => Go(NeedsPage), needs.Count == 0 ? null : needs.Count.ToString()));
            Get<ItemsControl>("Pins").ItemsSource = s.entries.Where(e => e.pin && e.HasText).ToList();
        }

        void Go(string p) { if (p.StartsWith("cat:") && app.Store.categories.All(c => c.name != p.Substring(4))) p = "cat:" + app.Store.categories[0].name; ShowPage(p); }

        // A home card: heading, a figure on the right, text, content, and one button at the bottom.
        Glow Tell(string head, string text, UIElement content, string button, Action act, string figure = null)
        {
            var p = new DockPanel { Margin = new Thickness(22, 18, 22, 18), LastChildFill = false }; var top = new DockPanel();
            if (figure != null) { var f = new TextBlock { Text = figure, FontSize = 21, FontWeight = FontWeights.SemiBold, Foreground = Res("Ink"), FontFamily = (FontFamily)Application.Current.Resources["Display"], VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(f, Dock.Right); top.Children.Add(f); }
            top.Children.Add(new TextBlock { Text = head, FontSize = 14, Foreground = Res("Dim"), VerticalAlignment = VerticalAlignment.Center });
            foreach (var x in new[] { top, text == null ? null : Words(text, 15, "Ink", 8), content }) if (x != null) { DockPanel.SetDock(x, Dock.Top); p.Children.Add(x); }
            if (button != null) { var b = Act(button, null, act); b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 14, 0, 0); DockPanel.SetDock(b, Dock.Bottom); p.Children.Add(b); }
            var g = Card(p, "#050505"); g.Radius = 18; return g;
        }

        static TextBlock Middle(TextBlock t) { t.TextAlignment = TextAlignment.Center; return t; }

        Grid Pair(string left, string right)
        {
            var g = new Grid { Margin = new Thickness(0, 5, 0, 3) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(148) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            var a = new TextBlock { Text = left, FontSize = 14, Foreground = Res("Ink"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0) }; var b = new TextBlock { Text = right, FontSize = 13, Foreground = Res("Dim"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(b, 1); g.Children.Add(a); g.Children.Add(b); return g;
        }

        static Grid Bar(int[] parts, string[] colors)
        {
            var g = new Grid { Height = 10, Margin = new Thickness(0, 14, 0, 0) };
            for (var i = 0; i < parts.Length; i++)
            {
                if (parts[i] == 0) continue;
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(parts[i], GridUnitType.Star) });
                var b = new Border { CornerRadius = new CornerRadius(5), Background = (Brush)new BrushConverter().ConvertFromString(colors[i]), Margin = new Thickness(0, 0, 4, 0) };
                Grid.SetColumn(b, g.ColumnDefinitions.Count - 1); g.Children.Add(b);
            }
            return g;
        }

        // "tool #12" is one, "tool #75–#78" is four.
        static int PrCount(string title)
        {
            var n = System.Text.RegularExpressions.Regex.Matches(title, @"#(\d+)").Cast<System.Text.RegularExpressions.Match>().Select(m => int.Parse(m.Groups[1].Value)).ToList();
            return n.Count == 2 && title.Contains("–") ? n[1] - n[0] + 1 : n.Count;
        }

        void RowButton(object o, RoutedEventArgs e)
        {
            var b = e.OriginalSource as Button; var skill = b == null ? null : b.DataContext as SkillProof;
            if (skill != null)
            {
                Cards(skill.Skill, skill.Entries.Count > 0 ? "Your work that names it. This is what to talk about." : "None of your projects, jobs, papers or open source entries name this. If you used it somewhere, edit that entry and say how. If not, be ready for the question or take it off your skills.",
                    skill.Entries.Count > 0 ? skill.Entries : app.Store.In("Skills").Where(x => JobCheck.Names(x, skill.Skill, false)));
                Leave();
                return;
            }
            var en = b == null ? null : b.DataContext as Entry;
            if (en == null) return;
            var tag = b.Tag as string;
            if (tag == "copy" || tag == "tex") Toast(App.Copy(app.Store.Fill(en.Value(tag == "tex"))) ? "Copied " + en.title + (tag == "tex" ? " as LaTeX" : "") : "The clipboard is busy. Try again.");
            else if (tag == "edit") Edit(en);
            else if (tag == "open") OpenLink(en.Shown);
            else if (tag == "more")
            {
                var grid = (Grid)((FrameworkElement)b.Parent).Parent;
                var body = (TextBlock)grid.Children.OfType<StackPanel>().First(p => Grid.GetColumn(p) == 1).Children[0];
                var open = double.IsPositiveInfinity(body.MaxHeight); body.MaxHeight = open ? 86 : double.PositiveInfinity; b.Content = open ? "Show all" : "Show less";
            }
        }

        void OpenLink(string link)
        {
            Uri u; // only web links: the data file must not be able to start programs
            if (Uri.TryCreate(link, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http")) Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
            else Toast("That is not a web link. It should start with https://");
        }

        // ---- editor
        void Edit(Entry e)
        {
            editing = e;
            Get<TextBlock>("EdHead").Text = e == null ? "Add entry" : "Edit entry";
            var cat = Get<ComboBox>("EdCat"); cat.ItemsSource = app.Store.categories.Select(c => c.name).Where(n => n != Store.ResumeCategory).ToList();
            cat.SelectedItem = e != null ? e.category : page.StartsWith("cat:") ? page.Substring(4) : app.Store.categories[0].name;
            Get<TextBox>("EdTitle").Text = e == null ? "" : e.title; Get<TextBox>("EdText").Text = e == null ? "" : e.text ?? ""; Get<TextBox>("EdTex").Text = e == null ? "" : e.tex ?? "";
            Get<TextBox>("EdKeys").Text = e == null ? "" : e.keys ?? ""; Get<TextBox>("EdNote").Text = e == null ? "" : e.note ?? ""; Get<TextBox>("EdStory").Text = e == null ? "" : e.story ?? "";
            Get<TextBox>("EdNewCat").Text = ""; Get<FrameworkElement>("EdTexBox").Visibility = Entry.TexOn ? Visibility.Visible : Visibility.Collapsed;
            Get<CheckBox>("EdCheck").IsChecked = e != null && e.status == "check"; Get<CheckBox>("EdPin").IsChecked = e != null && e.pin;
            Get<Button>("EdDelete").Visibility = e == null ? Visibility.Hidden : Visibility.Visible;
            Get<TextBlock>("EdError").Text = ""; Get<Border>("Editor").Visibility = Visibility.Visible; Motion.Enter(Get<Border>("Editor"), 150, 0);
            Window.Dispatcher.BeginInvoke(new Action(() => Get<TextBox>(e == null ? "EdTitle" : "EdText").Focus()), DispatcherPriority.Input); // after it is on screen
        }

        void CloseEditor() { editing = null; Get<Border>("Editor").Visibility = Visibility.Collapsed; }

        void SaveEntry()
        {
            Func<string, string> t = n => Get<TextBox>(n).Text.Replace("\r", "").Trim('\n', ' ');
            var err = Get<TextBlock>("EdError");
            if (t("EdTitle") == "") { err.Text = "Give it a name first."; return; }
            var no = Guard.Refuse(t("EdTitle"), t("EdText")) ?? Guard.Refuse("", t("EdTex")) ?? Guard.Refuse("", t("EdNote")) ?? Guard.Refuse("", t("EdStory"));
            if (no != null) { err.Text = no + " Kontext does not store those. Use a password manager instead."; return; }
            var list = app.Store.entries; var at = editing == null ? -1 : list.IndexOf(editing);
            var fresh = t("EdNewCat"); var cats = app.Store.categories.ToList();
            var known = cats.FirstOrDefault(c => string.Equals(c.name, fresh, StringComparison.CurrentCultureIgnoreCase));
            if (known != null && known.name == Store.ResumeCategory) { err.Text = "That category is filled from your résumé file. Pick another name."; return; }
            if (fresh != "" && known == null) app.Store.categories.Add(known = new Category { name = fresh, group = "My categories", popup = true });
            var e = new Entry { category = fresh != "" ? known.name : (string)Get<ComboBox>("EdCat").SelectedItem, title = t("EdTitle"), text = t("EdText"), tex = t("EdTex"), keys = t("EdKeys"), note = t("EdNote"), story = t("EdStory"), pin = Get<CheckBox>("EdPin").IsChecked == true };
            e.status = !e.HasText ? "fill" : Get<CheckBox>("EdCheck").IsChecked == true ? "check" : "";
            var before = list.ToList();
            if (at >= 0) list[at] = e; else list.Add(e);
            if (!app.Save()) { app.Store.entries = before; app.Store.categories = cats; err.Text = "Not saved. See the message at the bottom."; return; }
            CloseEditor(); Again(); Toast("Saved " + e.title);
        }

        void DeleteEntry()
        {
            if (MessageBox.Show(Window, "Delete “" + editing.title + "”?", "Kontext", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            var before = app.Store.entries.ToList(); app.Store.entries.Remove(editing);
            if (!app.Save()) { app.Store.entries = before; return; }
            CloseEditor(); Again(); Toast("Deleted");
        }

        void Again() { if (find.Text.Trim().Length > 0) { BuildNav(); ShowSearch(); } else ShowPage(page); }

        // ---- applications
        DataGrid apps;
        JobApp picked; // the row last clicked; the grid forgets it when a button takes focus
        JobApp Current { get { apps.CommitEdit(DataGridEditingUnit.Row, true); return app.Store.applications.Contains(picked) ? picked : null; } }

        void BuildApps()
        {
            apps = Get<DataGrid>("Apps");
            var edit = new Style(typeof(TextBox), (Style)Application.Current.Resources[typeof(TextBox)]); edit.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(2, 1, 2, 1)));
            var wrap = new Style(typeof(TextBlock)); wrap.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis)); wrap.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            Action<string, string, double> col = (h, p, w) => apps.Columns.Add(new DataGridTextColumn { Header = h, Binding = new Binding(p), Width = new DataGridLength(w, DataGridLengthUnitType.Star), EditingElementStyle = edit, ElementStyle = wrap });
            col("Company", "company", 1.3); col("Role", "role", 1.6);
            apps.Columns.Add(new DataGridComboBoxColumn { Header = "Status", SelectedItemBinding = new Binding("status"), ItemsSource = Statuses, Width = 130, ElementStyle = new Style(typeof(ComboBox)) { Setters = { new Setter(Control.TemplateProperty, XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ComboBox'><TextBlock Text='{TemplateBinding SelectionBoxItem}' VerticalAlignment='Center'/></ControlTemplate>")) } }, EditingElementStyle = (Style)Application.Current.Resources[typeof(ComboBox)] });
            col("Date", "date", .8); col("Next step", "next", 1.8); col("Link", "link", 1.4);
            apps.CurrentCellChanged += (o, e) => { if (apps.CurrentCell.IsValid && apps.CurrentCell.Item is JobApp) picked = (JobApp)apps.CurrentCell.Item; };
            apps.CellEditEnding += (o, e) => { if (e.EditAction == DataGridEditAction.Commit) Window.Dispatcher.BeginInvoke(new Action(() => { apps.CommitEdit(DataGridEditingUnit.Row, true); if (app.Save()) AppsNote(); }), DispatcherPriority.Background); };
            On("AppAdd", () =>
            {
                var a = new JobApp { date = DateTime.Today.ToString("yyyy-MM-dd") };
                app.Store.applications.Insert(0, a); app.Save(); ShowApps(); BuildNav();
                apps.Focus(); apps.CurrentCell = new DataGridCellInfo(a, apps.Columns[0]); apps.BeginEdit();
            });
            On("AppUse", () =>
            {
                var a = Current; if (a == null) { Toast("Click a row first."); return; }
                var was = a.active; foreach (var x in app.Store.applications) x.active = false; a.active = !was; app.Save(); apps.Items.Refresh(); AppsNote();
            });
            On("AppOpen", () => { var a = Current; if (a == null) Toast("Click a row first."); else OpenLink(a.link); });
            On("AppRemove", () =>
            {
                var a = Current; if (a == null) { Toast("Click a row first."); return; }
                if (MessageBox.Show(Window, "Remove the application for “" + a.company + "”?", "Kontext", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
                app.Store.applications.Remove(a); app.Save(); ShowApps(); BuildNav();
            });
        }

        void ShowApps() { apps.ItemsSource = null; apps.ItemsSource = app.Store.applications; AppsNote(); }
        void AppsNote()
        {
            var a = app.Store.Active;
            Get<TextBlock>("AppsNote").Text = a == null ? "Double-click a cell to edit. Mark one with “Use in templates” to fill {company} and {role}." : "Templates now use: " + a.company + (string.IsNullOrEmpty(a.role) ? " (no role yet)" : ", " + a.role);
        }

        // ---- job check
        void CheckJob()
        {
            var o = Get<StackPanel>("JobOut"); o.Children.Clear(); var text = Get<TextBox>("Job").Text;
            if (text.Trim().Length == 0) return;
            var r = JobCheck.Run(text, app.Store);
            Action<string, IEnumerable<string>, string, string> part = (head, list, sep, none) =>
            {
                o.Children.Add(new TextBlock { Text = head, Style = (Style)Window.Resources["H2"] });
                var s = string.Join(sep, list);
                o.Children.Add(new TextBlock { Text = s == "" ? none : s, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 22, Foreground = (Brush)Application.Current.Resources[s == "" ? "Dim" : "Ink"] });
            };
            part("On your résumé", r.InResume, ", ", "No matches.");
            part("In Kontext, but not on your résumé", r.InContext, ", ", "Nothing.");
            part("In the ad, but nowhere in your data", r.Missing, ", ", "Nothing.");
            part("Read these lines closely", r.Lines, "\n", "No line about language, enrolment, hours or start date was found.");
        }

        // ---- settings
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        void BuildSettings()
        {
            Action<string, Action<bool>> flag = (n, set) => { RoutedEventHandler h = (o, e) => { if (syncing) return; set(((CheckBox)o).IsChecked == true); app.Save(); app.Apply(); }; Get<CheckBox>(n).Checked += h; Get<CheckBox>(n).Unchecked += h; };
            flag("Suggest", v => app.Store.settings.suggestions = v); flag("Quick", v => app.Store.settings.suggestions = v);
            flag("RightClick", v => app.Store.settings.rightClick = v); flag("TabKey", v => app.Store.settings.tabAccepts = v);
            Get<TextBox>("Hotkey").LostKeyboardFocus += (o, e) => { var t = ((TextBox)o).Text.Trim(); if (t != app.Store.settings.hotkey) { app.Store.settings.hotkey = t; app.Save(); app.Apply(); } };
            Get<TextBox>("Excluded").LostKeyboardFocus += (o, e) => { app.Store.settings.excluded = ((TextBox)o).Text.Split(',').Select(x => x.Trim()).Select(x => x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? x.Substring(0, x.Length - 4) : x).Where(x => x != "").ToList(); app.Save(); app.Apply(); };
            flag("Latex", v => app.Store.settings.latex = v);
            Get<TextBox>("Dates").LostKeyboardFocus += (o, e) => SaveDates();
            On("PickResume", () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = "LaTeX résumé (*.tex)|*.tex" };
                if (d.ShowDialog(Window) != true) return;
                app.Store.settings.resumePath = d.FileName; app.Store.settings.latex = true;
                if (!app.Store.categories.Any(c => c.name == Store.ResumeCategory)) app.Store.categories.Add(new Category { name = Store.ResumeCategory, group = "Write", popup = true });
                if (!app.Save()) return;
                app.LoadResume(); app.Apply(); BuildNav(); Toast("Found " + app.Store.Resume.Count + " blocks in that résumé.");
            });
            On("Backup", () =>
            {
                var d = new Microsoft.Win32.SaveFileDialog { Filter = "Kontext backup (*.json)|*.json", FileName = "kontext-backup-" + DateTime.Today.ToString("yyyy-MM-dd") + ".json" };
                if (d.ShowDialog(Window) != true) return;
                try { File.Copy(app.Store.FilePath, d.FileName, true); Toast("Backup saved. It holds your personal details, so keep it private."); }
                catch (Exception e) { Toast("No backup made: " + e.Message); }
            });
            On("RestoreBackup", () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = "Kontext backup (*.json)|*.json" };
                if (d.ShowDialog(Window) != true) return;
                Store s; try { s = Store.Load(d.FileName); } catch (Exception) { Toast("That file is not a Kontext backup. Nothing was changed."); return; }
                if (MessageBox.Show(Window, "Replace everything in Kontext with the " + s.entries.Count + " entries in this backup?", "Kontext", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
                var old = app.Store; s.FilePath = old.FilePath; app.Store = s;
                if (!app.Save()) { app.Store = old; return; }
                app.LoadResume(); app.LoadWords(); app.Apply(); BuildNav(); Toast("Backup loaded.");
            });
            On("ShowFile", () => Process.Start("explorer.exe", "/select,\"" + app.Store.FilePath + "\""));
            RoutedEventHandler auto = (o, e) =>
            {
                if (syncing) return;
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                    if (((CheckBox)o).IsChecked == true) k.SetValue("Kontext", "\"" + Assembly.GetExecutingAssembly().Location + "\" --tray"); else if (StartsWithWindows(k)) k.DeleteValue("Kontext", false);
            };
            Get<CheckBox>("AutoStart").Checked += auto; Get<CheckBox>("AutoStart").Unchecked += auto;
        }

        // One date per line: 2027-04-01 Move in
        void SaveDates()
        {
            var list = new List<DateItem>(); DateTime d;
            foreach (var line in Get<TextBox>("Dates").Text.Split('\n').Select(l => l.Trim()).Where(l => l != ""))
            {
                var p = line.Split(new[] { ' ' }, 2);
                if (p.Length < 2 || !DateTime.TryParseExact(p[0], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)) { Toast("Dates not saved. Write each one like this: 2027-04-01 Move in"); return; }
                list.Add(new DateItem { date = p[0], label = p[1].Trim() });
            }
            if (DateLines(list) == DateLines(app.Store.dates)) return;
            app.Store.dates = list; app.Save();
        }
        static string DateLines(IEnumerable<DateItem> l) { return string.Join("\n", l.Select(x => x.date + " " + x.label)); }

        // Another copy of Kontext may have its own entry, so the path must be ours.
        static bool StartsWithWindows(Microsoft.Win32.RegistryKey k)
        {
            var v = k == null ? null : k.GetValue("Kontext") as string;
            return v != null && v.IndexOf(Assembly.GetExecutingAssembly().Location, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void LastAppNote() { Get<TextBlock>("LastApp").Text = app.Hooks.LastApp == "" ? "" : "Last app you typed in: " + app.Hooks.LastApp; }

        public void SyncSettings()
        {
            syncing = true;
            var s = app.Store.settings;
            Get<CheckBox>("Suggest").IsChecked = Get<CheckBox>("Quick").IsChecked = s.suggestions; Get<CheckBox>("RightClick").IsChecked = s.rightClick; Get<CheckBox>("TabKey").IsChecked = s.tabAccepts;
            Get<CheckBox>("Latex").IsChecked = s.latex; Get<TextBox>("Dates").Text = DateLines(app.Store.dates);
            Get<TextBlock>("ResumeNote").Text = string.IsNullOrEmpty(s.resumePath) ? "Optional. Kontext reads it and never changes it." : s.resumePath;
            Get<TextBox>("Hotkey").Text = s.hotkey; Get<TextBox>("Excluded").Text = string.Join(", ", s.excluded);
            Get<TextBlock>("HotkeyNote").Text = app.HotkeyOk ? "Works in any app. Example: Ctrl+Alt+J" : "This hotkey is not valid or another app uses it. Try Ctrl+Alt+J.";
            Get<TextBlock>("HotkeyNote").Foreground = (Brush)Application.Current.Resources[app.HotkeyOk ? "Dim" : "Warn"];
            Get<TextBlock>("DataNote").Text = app.Store.FilePath + "\nStays on this PC and is not backed up for you. Save a backup now and then.";
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)) Get<CheckBox>("AutoStart").IsChecked = StartsWithWindows(k);
            syncing = false;
        }
    }
}
