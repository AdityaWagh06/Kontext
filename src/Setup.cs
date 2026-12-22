// One-file installer and uninstaller. Per user, so it needs no administrator rights. Kontext.exe is embedded as a resource.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.Win32;

[assembly: AssemblyTitle("Kontext setup")]

static class Setup
{
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Kontext");
    static readonly string Exe = Path.Combine(Dir, "Kontext.exe"), Remover = Path.Combine(Dir, "Uninstall.exe");
    static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Kontext");
    static readonly string StartLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Kontext.lnk");
    static readonly string DeskLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Kontext.lnk");
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Kontext", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    [STAThread]
    static int Main(string[] args)
    {
        var remove = args.Contains("--uninstall");
        try
        {
            if (args.Contains("--quiet")) { if (remove) Uninstall(false); else Install(false); return 0; }
            Window w; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Setup.xaml")) w = (Window)XamlReader.Load(s);
            var option = (CheckBox)w.FindName("Option"); var go = (Button)w.FindName("Go"); var info = (TextBlock)w.FindName("Info");
            ((TextBlock)w.FindName("Head")).Text = remove ? "Remove Kontext" : "Install Kontext";
            info.Text = remove ? "This removes the app from your account. Your saved entries stay on this PC unless you tick the box."
                : "Your details in one place, ready to put into any form. No account and no internet connection needed. It installs only for you.";
            option.Content = remove ? "Also delete my saved entries. This cannot be undone." : "Add a desktop shortcut"; option.IsChecked = !remove;
            go.Content = remove ? "Remove" : "Install";
            go.Click += (o, e) =>
            {
                try
                {
                    if (remove) Uninstall(option.IsChecked == true);
                    else { Install(option.IsChecked == true); Process.Start(new ProcessStartInfo(Exe) { WorkingDirectory = Dir }); }
                    w.Close();
                }
                catch (Exception x) { info.Text = "That did not work: " + x.Message; go.Content = "Try again"; }
            };
            new Application().Run(w);
            return 0;
        }
        catch (Exception x) { if (!args.Contains("--quiet")) MessageBox.Show(x.Message, "Kontext setup"); return 1; }
    }

    static void Install(bool desktop)
    {
        StopInstalled();
        Directory.CreateDirectory(Dir);
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Kontext.exe"))
        {
            if (s == null) throw new InvalidOperationException("This setup file is incomplete. Download it again.");
            using (var f = File.Create(Exe)) s.CopyTo(f);
        }
        var me = Assembly.GetExecutingAssembly().Location;
        if (!string.Equals(me, Remover, StringComparison.OrdinalIgnoreCase)) File.Copy(me, Remover, true);
        Shortcut(StartLink); if (desktop) Shortcut(DeskLink);
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", "Kontext"); k.SetValue("DisplayIcon", Exe); k.SetValue("Publisher", "Kontext");
            k.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3)); k.SetValue("InstallLocation", Dir);
            k.SetValue("UninstallString", "\"" + Remover + "\" --uninstall"); k.SetValue("QuietUninstallString", "\"" + Remover + "\" --uninstall --quiet");
            k.SetValue("EstimatedSize", (int)((new FileInfo(Exe).Length + new FileInfo(Remover).Length) / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    static void Uninstall(bool data)
    {
        StopInstalled();
        foreach (var l in new[] { StartLink, DeskLink }) if (File.Exists(l)) File.Delete(l);
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
        {
            // Only our own entry: a copy run from another folder may have its own.
            var v = k == null ? null : k.GetValue("Kontext") as string;
            if (v != null && v.IndexOf(Exe, StringComparison.OrdinalIgnoreCase) >= 0) k.DeleteValue("Kontext");
        }
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        if (File.Exists(Exe)) File.Delete(Exe);
        if (data && Directory.Exists(Data)) Directory.Delete(Data, true);
        // This program cannot delete itself while it runs, so a hidden command does it a moment later. rmdir without /s only removes an empty folder.
        Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del \"" + Remover + "\" & rmdir \"" + Dir + "\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
    }

    // Stops only the installed copy. Kontext writes its data file in one step, so stopping it cannot damage the file.
    static void StopInstalled()
    {
        foreach (var p in Process.GetProcessesByName("Kontext"))
            try { if (string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
    }

    static void Shortcut(string path)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic l = shell.CreateShortcut(path);
        l.TargetPath = Exe; l.WorkingDirectory = Dir; l.Description = "Your details, ready for any form"; l.Save();
    }
}
