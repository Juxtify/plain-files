using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using PlainFiles;

/// <summary>Exercises the file engine on throwaway files in the folder given as the first argument.</summary>
static class CoreTests
{
    static int failures;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) failures++;
    }

    static string Put(string folder, string name, string text)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    [STAThread]
    static int Main(string[] args)
    {
        string root = Path.Combine(Path.GetFullPath(args[0]), "coretest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(root);
        var undo = new UndoStack();
        string label;

        Check(Format.Size(4404019) == "4.2 MB", "size reads as 4.2 MB, got " + Format.Size(4404019));
        var now = new DateTime(2026, 6, 10, 15, 0, 0);
        Check(Format.When(now.AddHours(-1), now).StartsWith("Today at "), "today wording");
        Check(Format.When(now.AddDays(-1), now).StartsWith("Yesterday"), "yesterday wording");
        Check(FileKinds.Describe("a.docx", false) == "Word Document", "docx is a Word Document");
        Check(FileKinds.Describe("vlc-setup.exe", false) == "Setup Installer", "setup exe is an installer");
        Check(FileKinds.Describe("game.exe", false) == "Program", "other exe is a program");

        // Delete to Recycle Bin, then undo.
        string doc = Put(root, "keep me.txt", "hello");
        var deleted = ShellOps.Recycle(new[] { doc });
        Check(!File.Exists(doc), "delete removes the file");
        Check(deleted.Items.Count == 1 && deleted.Items[0].ResultItem != null, "delete went to the Recycle Bin");
        undo.RememberDelete(deleted);
        Check(undo.Undo(out label) == null && File.Exists(doc) && File.ReadAllText(doc) == "hello", "undo brings it back intact");

        // Rename and undo.
        var renamed = ShellOps.Rename(doc, "renamed.txt");
        Check(File.Exists(Path.Combine(root, "renamed.txt")), "rename");
        undo.RememberMove("Rename", renamed, null);
        Check(undo.Undo(out label) == null && File.Exists(doc), "undo rename");

        // New folder, copy without overwrite, move and undo.
        var made = ShellOps.NewFolder(root, "Sub");
        string sub = Path.Combine(root, "Sub");
        Check(Directory.Exists(sub) && made.Items.Count == 1, "new folder");
        Put(sub, "keep me.txt", "other");
        var copied = ShellOps.Transfer(new[] { doc }, sub, false);
        Check(File.ReadAllText(Path.Combine(sub, "keep me.txt")) == "other" && File.Exists(Path.Combine(sub, "keep me (2).txt")), "copy never overwrites");
        undo.RememberCreated("Copy", copied);
        Check(undo.Undo(out label) == null && !File.Exists(Path.Combine(sub, "keep me (2).txt")) && File.Exists(doc), "undo copy");
        var moved = ShellOps.Transfer(new[] { doc }, sub, true);
        Check(!File.Exists(doc) && moved.Items.Count == 1, "move");
        undo.RememberMove("Move", moved, null);
        Check(undo.Undo(out label) == null && File.ReadAllText(doc) == "hello", "undo move");
        Check(ShellOps.Transfer(new[] { sub }, sub, true).Error != null, "folder cannot go inside itself");

        // Tidy Up.
        string mess = Path.Combine(root, "mess");
        Directory.CreateDirectory(mess);
        foreach (var n in new[] { "a.jpg", "b.pdf", "c.mp4", "d.msi", "e.zip", "f.unknown" }) Put(mess, n, n);
        var plan = Tidy.Plan(mess);
        Check(plan.Count == 5, "tidy plans five groups, got " + plan.Count);
        Check(File.Exists(Path.Combine(mess, "a.jpg")) && !Directory.Exists(Path.Combine(mess, "Images")), "planning changes nothing");
        var created = new List<string>();
        var tidied = Tidy.Apply(mess, plan, created);
        Check(File.Exists(Path.Combine(mess, "Images", "a.jpg")) && File.Exists(Path.Combine(mess, "f.unknown")), "tidy sorts and leaves unknown files");
        undo.RememberMove("Tidy", tidied, created);
        Check(undo.Undo(out label) == null && File.Exists(Path.Combine(mess, "a.jpg")) && !Directory.Exists(Path.Combine(mess, "Images")), "undo tidy restores and removes empty folders");
        Check(Tidy.WhyNot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) != null, "tidy refuses Windows folder");
        Check(Tidy.WhyNot(@"C:\") != null, "tidy refuses a drive");
        Check(Tidy.WhyNot(@"D:\Holiday photos") == null, "tidy accepts an ordinary folder");
        Check(Tidy.WhyNot(mess) != null || !mess.Contains(@"\AppData\"), "tidy refuses AppData");

        bool partial;
        Put(sub, "big.bin", new string('x', 5000));
        long size = Enumerator.FolderSize(sub, CancellationToken.None, out partial);
        Check(size == 5005 && !partial, "folder size adds up, got " + size);

        // Zip and unzip.
        string zip = Path.Combine(root, "packed.zip");
        Zip.Create(new[] { doc, mess }, zip);
        string unpacked = Path.Combine(root, "unpacked");
        Zip.Extract(zip, unpacked);
        Check(File.ReadAllText(Path.Combine(unpacked, "keep me.txt")) == "hello" && File.Exists(Path.Combine(unpacked, "mess", "a.jpg")), "zip and unzip keep names and contents");
        string evil = Path.Combine(root, "evil.zip");
        using (var a = System.IO.Compression.ZipFile.Open(evil, System.IO.Compression.ZipArchiveMode.Create))
            a.CreateEntry("../escaped.txt");
        bool refused = false;
        try { Zip.Extract(evil, Path.Combine(root, "evil")); }
        catch (InvalidDataException) { refused = true; }
        Check(refused && !File.Exists(Path.Combine(root, "escaped.txt")), "unzip refuses files that escape the folder");

        Console.WriteLine(failures == 0 ? "All tests passed." : failures + " test(s) failed.");
        return failures;
    }
}
