using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Download;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneFileSelectionFixture
    {
        [Test]
        public void changed_or_ambiguous_file_inventory_cannot_authorize_a_skip()
        {
            var files = new[]
            {
                new HygieneTransferFile { Index = 0, Name = "movie.mkv", Priority = 1 },
                new HygieneTransferFile { Index = 1, Name = "payload.exe", Priority = 1 }
            };
            HygieneFileSelection.Select(files, new[] { "payload.exe" }, new[] { "movie.mkv" }).Should().Equal(1);
            HygieneFileSelection.Select(files, new[] { "payload.exe" }, new[] { "changed.mkv" }).Should().BeNull();
            HygieneFileSelection.Select(files, new[] { "payload.exe", "payload.exe" }, new[] { "movie.mkv" }).Should().BeNull();
            files[1].Index = 0;
            HygieneFileSelection.Select(files, new[] { "payload.exe" }, new[] { "movie.mkv" }).Should().BeNull();
        }

        [Test]
        public void verification_requires_the_same_inventory_and_observed_zero_priority()
        {
            var files = new[]
            {
                new HygieneTransferFile { Index = 0, Name = "movie.mkv", Priority = 1 },
                new HygieneTransferFile { Index = 1, Name = "payload.exe", Priority = 1 }
            };
            HygieneFileSelection.Verify(files, new[] { "payload.exe" }, new[] { "movie.mkv" }).Should().BeFalse();
            files[1].Priority = 0;
            HygieneFileSelection.Verify(files, new[] { "payload.exe" }, new[] { "movie.mkv" }).Should().BeTrue();
            files[0].Name = "changed.mkv";
            HygieneFileSelection.Verify(files, new[] { "payload.exe" }, new[] { "movie.mkv" }).Should().BeFalse();
        }
    }
}
