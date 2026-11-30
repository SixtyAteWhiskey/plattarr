using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Modules;

namespace NzbDrone.Core.Hygiene
{
    public class HygieneFileStamp
    {
        public string RelativePath { get; set; }
        public bool Directory { get; set; }
        public long Length { get; set; }
        public long Modified { get; set; }
        public string Volume { get; set; }
        public string FileId { get; set; }
        public ulong Links { get; set; }
    }

    public interface IHygieneCleanupFileSystem
    {
        void ValidateRoots(IEnumerable<HygieneCleanupClient> settings);
        List<string> Candidates(string root);
        List<HygieneFileStamp> Snapshot(string path);
        bool HasExternalLinks(string path, IEnumerable<string> ignoredRoots);
        void Move(string source, string destination);
        void Purge(string path, IReadOnlyCollection<HygieneFileStamp> expected);
        bool Exists(string path);
    }

    public class HygieneCleanupFileSystem : IHygieneCleanupFileSystem
    {
        private readonly IDiskProvider _disk;
        private readonly IEnumerable<ILibraryRootSource> _libraries;
        private readonly IAppFolderInfo _folders;

        public HygieneCleanupFileSystem(IDiskProvider disk, IEnumerable<ILibraryRootSource> libraries, IAppFolderInfo folders)
        {
            _disk = disk;
            _libraries = libraries;
            _folders = folders;
        }

        public static string[] Paths(string text) => (text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        public static string FullPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            {
                throw new IOException("An absolute local path is required. Check remote path mappings.");
            }

            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }

        public static bool Within(string path, string root)
        {
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            path = FullPath(path);
            root = FullPath(root);
            return path.Equals(root, comparison) || path.StartsWith(root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar, comparison);
        }

        public static bool Overlaps(string left, string right) => Within(left, right) || Within(right, left);

        public static bool Excluded(string path, string patterns)
        {
            return HygieneSeedingPolicy.Values(patterns).Any(pattern => Regex.IsMatch(
                Path.GetFileName(path),
                "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100)));
        }

        public static void NoLinks(string path)
        {
            for (var current = FullPath(path); current != null; current = Path.GetDirectoryName(current))
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException("Symbolic links and junctions are protected from cleanup.");
                }
            }
        }

        public void ValidateRoots(IEnumerable<HygieneCleanupClient> settings)
        {
            var clients = settings.ToList();
            var roots = clients.SelectMany(client => HygieneCleanupFileSystem.Paths(client.ScanRoots)).Select(FullPath).ToList();
            var quarantines = clients.Where(client => !string.IsNullOrWhiteSpace(client.QuarantineRoot)).Select(client => FullPath(client.QuarantineRoot)).ToList();
            var protectedRoots = _libraries.SelectMany(library => library.GetLibraryRoots())
                .Concat(new[] { _folders.AppDataFolder, _folders.StartUpFolder }).Where(path => !string.IsNullOrWhiteSpace(path)).Select(FullPath).ToList();
            var all = roots.Concat(quarantines).ToList();
            foreach (var root in all)
            {
                if (Path.GetPathRoot(root) == root || !Directory.Exists(root) || protectedRoots.Any(library => Overlaps(root, library)))
                {
                    throw new ArgumentException("Use existing download and quarantine folders outside library, application, and filesystem roots.");
                }

                NoLinks(root);
            }

            if (all.Where((root, index) => all.Skip(index + 1).Any(other => Overlaps(root, other))).Any())
            {
                throw new ArgumentException("Download scan roots and quarantine folders must not overlap, including across clients.");
            }

            foreach (var ignoredRoot in clients.SelectMany(client => HygieneCleanupFileSystem.Paths(client.IgnoredLinkRoots)))
            {
                NoLinks(ignoredRoot);
                if (!Directory.Exists(ignoredRoot) || protectedRoots.Any(library => Overlaps(ignoredRoot, library)))
                {
                    throw new ArgumentException("Ignored hardlink folders must exist outside the library and application folders.");
                }
            }
        }

        public List<string> Candidates(string root)
        {
            NoLinks(root);
            return Directory.EnumerateFileSystemEntries(FullPath(root)).OrderBy(path => path, StringComparer.Ordinal).ToList();
        }

        public List<HygieneFileStamp> Snapshot(string path)
        {
            path = FullPath(path);
            NoLinks(path);
            var result = new List<HygieneFileStamp>();
            var pending = new Stack<string>();
            pending.Push(path);
            while (pending.TryPop(out var entry))
            {
                if (result.Count >= 100000)
                {
                    throw new IOException("The cleanup scan exceeded its safe entry limit.");
                }

                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException("A symbolic link or junction is protected from cleanup.");
                }

                var directory = (attributes & FileAttributes.Directory) != 0;
                var identity = directory ? null : _disk.GetFileLinkInfo(entry);
                if (!directory && (identity == null || identity.LinkCount == 0 || string.IsNullOrEmpty(identity.FileId) || string.IsNullOrEmpty(identity.Volume)))
                {
                    throw new IOException("The filesystem could not confirm file identity and hardlink counts.");
                }

                result.Add(new HygieneFileStamp
                {
                    RelativePath = Path.GetRelativePath(path, entry),
                    Directory = directory,
                    Length = directory ? 0 : new FileInfo(entry).Length,
                    Modified = File.GetLastWriteTimeUtc(entry).Ticks,
                    Volume = identity?.Volume,
                    FileId = identity?.FileId,
                    Links = identity?.LinkCount ?? 0
                });

                if (directory)
                {
                    foreach (var child in Directory.EnumerateFileSystemEntries(entry))
                    {
                        pending.Push(child);
                    }
                }
            }

            return result.OrderBy(stamp => stamp.RelativePath, StringComparer.Ordinal).ToList();
        }

        public static bool Same(IReadOnlyCollection<HygieneFileStamp> expected, IReadOnlyCollection<HygieneFileStamp> current)
        {
            return expected != null && current != null && expected.Count == current.Count &&
                   expected.OrderBy(file => file.RelativePath, StringComparer.Ordinal).Zip(current.OrderBy(file => file.RelativePath, StringComparer.Ordinal))
                       .All(pair => pair.First.RelativePath == pair.Second.RelativePath && pair.First.Directory == pair.Second.Directory &&
                                    pair.First.Length == pair.Second.Length && pair.First.Modified == pair.Second.Modified &&
                                    pair.First.Volume == pair.Second.Volume && pair.First.FileId == pair.Second.FileId && pair.First.Links == pair.Second.Links);
        }

        public bool HasExternalLinks(string path, IEnumerable<string> ignoredRoots)
        {
            var files = Snapshot(path).Where(file => !file.Directory).ToList();
            if (files.Count == 0)
            {
                throw new IOException("An empty download cannot establish hardlink status.");
            }

            var ignored = new Dictionary<(string Volume, string FileId), int>();
            var seenPaths = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (var root in ignoredRoots)
            {
                if (Overlaps(root, path))
                {
                    throw new IOException("An ignored hardlink root overlaps this download.");
                }

                foreach (var file in Snapshot(root).Where(file => !file.Directory))
                {
                    var fullPath = FullPath(Path.Combine(root, file.RelativePath));
                    if (!seenPaths.Add(fullPath))
                    {
                        continue;
                    }

                    var key = (file.Volume, file.FileId);
                    ignored[key] = ignored.GetValueOrDefault(key) + 1;
                }
            }

            return files.Any(file => file.Links > (ulong)(1 + ignored.GetValueOrDefault((file.Volume, file.FileId))));
        }

        public bool Exists(string path)
        {
            try
            {
                File.GetAttributes(FullPath(path));
                return true;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                return false;
            }
        }

        public void Move(string source, string destination)
        {
            NoLinks(source);
            NoLinks(Path.GetDirectoryName(destination));
            if (Exists(destination))
            {
                throw new IOException("The destination already exists; no files were overwritten.");
            }

            // Atomic rename only. Cross-device moves fail instead of copying then deleting.
            if (Directory.Exists(source))
            {
                Directory.Move(source, destination);
            }
            else
            {
                var marker = Path.Combine(Path.GetDirectoryName(destination), ".plattarr-volume-" + Guid.NewGuid().ToString("N"));
                try
                {
                    using (new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                    }

                    if (_disk.GetFileLinkInfo(source)?.Volume is not { } volume || _disk.GetFileLinkInfo(marker)?.Volume != volume)
                    {
                        throw new IOException("Quarantine and source must be on the same filesystem for an atomic move.");
                    }
                }
                finally
                {
                    File.Delete(marker);
                }

                File.Move(source, destination);
            }
        }

        public void Purge(string path, IReadOnlyCollection<HygieneFileStamp> expected)
        {
            if (!Same(expected, Snapshot(path)) || expected.Any(file => !file.Directory && file.Links != 1))
            {
                throw new IOException("Quarantined content changed or gained hardlinks; review it before purging.");
            }

            foreach (var file in expected.Where(file => !file.Directory))
            {
                var fullPath = file.RelativePath == "." ? path : Path.Combine(path, file.RelativePath);
                NoLinks(fullPath);
                var current = Snapshot(fullPath).Single();
                if (current.FileId != file.FileId || current.Volume != file.Volume || current.Links != 1 ||
                    current.Length != file.Length || current.Modified != file.Modified)
                {
                    throw new IOException("A quarantined file changed during purge; remaining files were preserved.");
                }

                File.Delete(fullPath);
            }

            foreach (var directory in expected.Where(file => file.Directory).OrderByDescending(file => file.RelativePath.Length))
            {
                var fullPath = directory.RelativePath == "." ? path : Path.Combine(path, directory.RelativePath);
                NoLinks(fullPath);
                Directory.Delete(fullPath, false);
            }
        }
    }
}
