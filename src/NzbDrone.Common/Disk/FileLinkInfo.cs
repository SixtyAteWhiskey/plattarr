namespace NzbDrone.Common.Disk
{
    public class FileLinkInfo
    {
        public string Volume { get; set; }
        public string FileId { get; set; }
        public ulong LinkCount { get; set; }
    }
}
