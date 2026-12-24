using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace PlainFiles
{
    /// <summary>Zip and unzip. Only ever writes to new names, so nothing is overwritten.</summary>
    public static class Zip
    {
        public static void Create(IList<string> paths, string zipFile)
        {
            bool finished = false;
            var stream = new FileStream(zipFile, FileMode.CreateNew);
            try
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    foreach (var path in paths)
                    {
                        if (Directory.Exists(path)) AddFolder(archive, path, Path.GetFileName(path));
                        else archive.CreateEntryFromFile(path, Path.GetFileName(path));
                    }
                }
                finished = true;
            }
            finally
            {
                stream.Dispose();
                // A half-written zip is our own file and useless, so it is removed.
                if (!finished) File.Delete(zipFile);
            }
        }

        private static void AddFolder(ZipArchive archive, string folder, string prefix)
        {
            var items = new List<Enumerator.Item>();
            if (!Enumerator.TryList(folder, items)) throw new IOException("Windows doesn't allow reading \"" + folder + "\".");
            if (items.Count == 0) archive.CreateEntry(prefix + "/");
            foreach (var item in items)
            {
                if (item.IsLink) continue;
                if (item.IsFolder) AddFolder(archive, item.FullPath, prefix + "/" + item.Name);
                else archive.CreateEntryFromFile(item.FullPath, prefix + "/" + item.Name);
            }
        }

        /// <summary>Unpacks into a folder that must not exist yet.</summary>
        public static void Extract(string zipFile, string newFolder)
        {
            if (Directory.Exists(newFolder) || File.Exists(newFolder)) throw new IOException("That folder already exists.");
            using (var archive = ZipFile.OpenRead(zipFile))
            {
                Directory.CreateDirectory(newFolder);
                string root = Path.GetFullPath(newFolder).TrimEnd('\\') + "\\";
                foreach (var entry in archive.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('/', '\\')));
                    // A crafted zip can name files like "..\..\x"; those must never leave the new folder.
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("This zip tries to put files outside its folder, so it was not unpacked.");
                    if (target.EndsWith("\\")) { Directory.CreateDirectory(target); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, false);
                }
            }
        }
    }
}
