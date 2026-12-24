using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Plain Files Setup")]
[assembly: AssemblyProduct("Plain Files")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

/// <summary>One-file installer. Installs for the current user only; no admin rights needed.
/// /quiet skips the questions. The same program, saved as Uninstall.exe, removes the app.</summary>
static class Setup
{
    private const string Name = "Plain Files";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PlainFiles";
    private static readonly string[] Files =
    {
        "PlainFiles.exe", "PlainFiles.exe.config", "Microsoft.Web.WebView2.Core.dll",
        "Microsoft.Web.WebView2.Wpf.dll", "WebView2Loader.dll", "LICENSE.txt", "NOTICE.txt"
    };

    private static string Target
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name); }
    }

    private static string[] Shortcuts
    {
        get
        {
            return new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk")
            };
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        bool quiet = Array.IndexOf(args, "/quiet") >= 0;
        bool remove = Array.IndexOf(args, "/uninstall") >= 0;
        try
        {
            if (!quiet && !Ask(remove
                    ? "Remove Plain Files from this PC?\n\nYour own files are not touched."
                    : "Install Plain Files?\n\nIt installs just for you, with a desktop icon and a Start menu entry."))
                return 0;
            while (Process.GetProcessesByName("PlainFiles").Length > 0)
            {
                if (quiet) return 2;
                if (MessageBox.Show("Please close Plain Files, then press OK.", Name, MessageBoxButtons.OKCancel) != DialogResult.OK) return 0;
            }
            if (remove) Uninstall();
            else Install();
            if (quiet) return 0;
            if (remove) MessageBox.Show("Plain Files was removed.", Name);
            else if (Ask("Plain Files is installed.\n\nOpen it now?")) Process.Start(Path.Combine(Target, "PlainFiles.exe"));
            return 0;
        }
        catch (Exception e)
        {
            if (!quiet) MessageBox.Show("That didn't work:\n\n" + e.Message, Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }

    private static bool Ask(string question)
    {
        return MessageBox.Show(question, Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    }

    private static void Install()
    {
        Directory.CreateDirectory(Target);
        long bytes = 0;
        foreach (var file in Files)
        {
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(file))
            using (var output = File.Create(Path.Combine(Target, file)))
            {
                source.CopyTo(output);
                bytes += output.Length;
            }
        }
        string uninstaller = Path.Combine(Target, "Uninstall.exe");
        string self = Assembly.GetExecutingAssembly().Location;
        if (!self.Equals(uninstaller, StringComparison.OrdinalIgnoreCase)) File.Copy(self, uninstaller, true);

        string program = Path.Combine(Target, "PlainFiles.exe");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        foreach (var link in Shortcuts)
        {
            var shortcut = shell.CreateShortcut(link);
            shortcut.TargetPath = program;
            shortcut.WorkingDirectory = Target;
            shortcut.Description = "A simple, friendly file manager";
            shortcut.Save();
        }

        // Lists the app under Settings > Apps, so it can be removed the normal way.
        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            key.SetValue("DisplayName", Name);
            key.SetValue("DisplayVersion", "1.0.0");
            key.SetValue("DisplayIcon", program);
            key.SetValue("InstallLocation", Target);
            key.SetValue("UninstallString", "\"" + uninstaller + "\" /uninstall");
            key.SetValue("QuietUninstallString", "\"" + uninstaller + "\" /uninstall /quiet");
            key.SetValue("EstimatedSize", (int)(bytes / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    private static void Uninstall()
    {
        foreach (var link in Shortcuts) File.Delete(link);
        foreach (var file in Files) File.Delete(Path.Combine(Target, file));
        Registry.CurrentUser.DeleteSubKey(UninstallKey, false);

        // A running program can't delete itself, so a short delayed command finishes the job.
        // rmdir without /s only removes the folder if nothing else is in it.
        string uninstaller = Path.Combine(Target, "Uninstall.exe");
        if (!File.Exists(uninstaller)) return;
        var clean = new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del \"" + uninstaller + "\" & rmdir \"" + Target + "\"");
        clean.CreateNoWindow = true;
        clean.UseShellExecute = false;
        clean.WorkingDirectory = Environment.SystemDirectory;
        Process.Start(clean);
    }
}
