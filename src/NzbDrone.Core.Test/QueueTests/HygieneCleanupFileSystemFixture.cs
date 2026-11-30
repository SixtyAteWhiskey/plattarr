using System;
using System.IO;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Modules;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneCleanupFileSystemFixture
    {
        private string _temp;
        private string _downloads;
        private string _quarantine;
        private Mock<IDiskProvider> _disk;
        private HygieneCleanupFileSystem _files;
        private HygieneCleanupClient _settings;

        [SetUp]
        public void Setup()
        {
            _temp = Path.Combine(Path.GetTempPath(), "plattarr-cleanup-" + Guid.NewGuid().ToString("N"));
            _downloads = Path.Combine(_temp, "downloads, with comma");
            _quarantine = Path.Combine(_temp, "quarantine");
            Directory.CreateDirectory(_downloads);
            Directory.CreateDirectory(_quarantine);
            var library = Path.Combine(_temp, "library");
            Directory.CreateDirectory(library);
            var libraries = new Mock<ILibraryRootSource>();
            libraries.Setup(source => source.GetLibraryRoots()).Returns(new[] { library });
            var folders = new Mock<IAppFolderInfo>();
            folders.SetupGet(info => info.AppDataFolder).Returns(Path.Combine(_temp, "appdata"));
            folders.SetupGet(info => info.StartUpFolder).Returns(Path.Combine(_temp, "app"));
            _disk = new Mock<IDiskProvider>();

            // Native identity/hardlink behavior is exercised by the shared DiskProvider fixture.
            // This fixture exercises real moves, traversal, changed contents, and nonrecursive purge.
            _disk.Setup(disk => disk.GetFileLinkInfo(It.IsAny<string>())).Returns((string path) => new FileLinkInfo
            {
                Volume = "same-device", FileId = File.ReadAllText(path), LinkCount = 1
            });
            _files = new HygieneCleanupFileSystem(_disk.Object, new[] { libraries.Object }, folders.Object);
            _settings = new HygieneCleanupClient { ScanRoots = _downloads, QuarantineRoot = _quarantine };
        }

        [TearDown]
        public void Cleanup()
        {
            Directory.Delete(_temp, true);
        }

        [Test]
        public void existing_nonoverlapping_download_and_quarantine_folders_are_required()
        {
            _files.ValidateRoots(new[] { _settings });
            HygieneCleanupFileSystem.Paths(_settings.ScanRoots).Should().Equal(_downloads);
            _settings.QuarantineRoot = Path.Combine(_downloads, "nested");
            Directory.CreateDirectory(_settings.QuarantineRoot);
            Action validate = () => _files.ValidateRoots(new[] { _settings });
            validate.Should().Throw<ArgumentException>();
            _settings.QuarantineRoot = _quarantine;
            _settings.ScanRoots = _temp;
            validate.Should().Throw<ArgumentException>();
        }

        [Test]
        public void overlapping_ignored_folders_do_not_hide_an_external_hardlink()
        {
            var source = Path.Combine(_downloads, "linked.bin");
            var ignored = Path.Combine(_temp, "cross-seed");
            var nested = Path.Combine(ignored, "nested");
            Directory.CreateDirectory(nested);
            File.WriteAllText(source, "shared");
            File.WriteAllText(Path.Combine(nested, "ignored.bin"), "shared");
            _disk.Setup(disk => disk.GetFileLinkInfo(It.IsAny<string>())).Returns(new FileLinkInfo
            {
                Volume = "same-device", FileId = "shared-file", LinkCount = 3
            });

            _files.HasExternalLinks(source, new[] { ignored, nested, ignored }).Should().BeTrue();
        }

        [Test]
        public void file_move_and_restore_preserve_the_manifest_without_overwriting()
        {
            var source = Path.Combine(_downloads, "original.bin");
            var target = Path.Combine(_quarantine, "quarantined.bin");
            File.WriteAllText(source, "original");
            var manifest = _files.Snapshot(source);
            _files.Move(source, target);
            File.Exists(source).Should().BeFalse();
            HygieneCleanupFileSystem.Same(manifest, _files.Snapshot(target)).Should().BeTrue();
            File.WriteAllText(source, "replacement");
            Action restore = () => _files.Move(target, source);
            restore.Should().Throw<IOException>();
            File.ReadAllText(source).Should().Be("replacement");
            File.ReadAllText(target).Should().Be("original");
            File.Delete(source);
            _files.Move(target, source);
            HygieneCleanupFileSystem.Same(manifest, _files.Snapshot(source)).Should().BeTrue();
        }

        [Test]
        public void file_move_refuses_a_different_device_without_copying_or_deleting()
        {
            var source = Path.Combine(_downloads, "source.bin");
            var target = Path.Combine(_quarantine, "target.bin");
            File.WriteAllText(source, "original");
            _disk.Setup(disk => disk.GetFileLinkInfo(It.Is<string>(path => path.StartsWith(_quarantine))))
                .Returns(new FileLinkInfo { Volume = "different-device", FileId = "marker", LinkCount = 1 });
            Action move = () => _files.Move(source, target);
            move.Should().Throw<IOException>();
            File.ReadAllText(source).Should().Be("original");
            Directory.EnumerateFileSystemEntries(_quarantine).Should().BeEmpty();
        }

        [Test]
        public void unexpected_files_prevent_purge_of_the_entire_directory()
        {
            var target = Path.Combine(_quarantine, "directory");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "original.bin"), "original");
            var manifest = _files.Snapshot(target);
            File.WriteAllText(Path.Combine(target, "unexpected.bin"), "new content");
            Action purge = () => _files.Purge(target, manifest);
            purge.Should().Throw<IOException>();
            Directory.GetFiles(target).Should().HaveCount(2);
        }

        [Test]
        public void verified_directory_purge_removes_only_the_recorded_content()
        {
            var target = Path.Combine(_quarantine, "directory");
            Directory.CreateDirectory(Path.Combine(target, "subdirectory"));
            File.WriteAllText(Path.Combine(target, "original.bin"), "one");
            File.WriteAllText(Path.Combine(target, "subdirectory", "another.bin"), "two");
            File.WriteAllText(Path.Combine(_quarantine, "unrelated.bin"), "keep");
            _files.Purge(target, _files.Snapshot(target));
            Directory.Exists(target).Should().BeFalse();
            File.ReadAllText(Path.Combine(_quarantine, "unrelated.bin")).Should().Be("keep");
        }

        [Test]
        public void new_hardlinks_and_unknown_file_identity_prevent_purge()
        {
            var target = Path.Combine(_quarantine, "file.bin");
            File.WriteAllText(target, "one");
            var manifest = _files.Snapshot(target);
            _disk.Setup(disk => disk.GetFileLinkInfo(target)).Returns(new FileLinkInfo { Volume = "same-device", FileId = "one", LinkCount = 2 });
            Action purge = () => _files.Purge(target, manifest);
            purge.Should().Throw<IOException>();
            File.Exists(target).Should().BeTrue();
            _disk.Setup(disk => disk.GetFileLinkInfo(target)).Returns((FileLinkInfo)null);
            purge.Should().Throw<IOException>();
        }

        [Test]
        [Platform(Exclude = "Win")]
        public void symlink_entries_and_symlink_ancestors_are_never_followed()
        {
            var protectedFile = Path.Combine(_temp, "library", "protected.bin");
            File.WriteAllText(protectedFile, "keep");
            File.CreateSymbolicLink(Path.Combine(_downloads, "linked.bin"), protectedFile);
            Action snapshot = () => _files.Snapshot(_downloads);
            snapshot.Should().Throw<IOException>();
            Directory.CreateSymbolicLink(Path.Combine(_quarantine, "linked-folder"), _downloads);
            snapshot = () => _files.Snapshot(Path.Combine(_quarantine, "linked-folder", "linked.bin"));
            snapshot.Should().Throw<IOException>();
            File.ReadAllText(protectedFile).Should().Be("keep");
        }

        [Test]
        public void path_claims_require_directory_boundaries()
        {
            HygieneCleanupFileSystem.Within(Path.Combine(_downloads, "file.bin"), _downloads).Should().BeTrue();
            HygieneCleanupFileSystem.Within(_downloads + "-different", _downloads).Should().BeFalse();
            HygieneCleanupFileSystem.Overlaps(_downloads, Path.Combine(_downloads, "nested")).Should().BeTrue();
        }
    }
}
