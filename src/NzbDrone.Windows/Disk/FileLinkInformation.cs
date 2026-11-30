using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NzbDrone.Common.Disk;

namespace NzbDrone.Windows.Disk
{
    internal static class FileLinkInformation
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct HandleInformation
        {
            public uint Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
            public uint VolumeSerial;
            public uint SizeHigh;
            public uint SizeLow;
            public uint Links;
            public uint IndexHigh;
            public uint IndexLow;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out HandleInformation information);

        public static FileLinkInfo Read(string path)
        {
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            {
                return null;
            }

            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!GetFileInformationByHandle(handle, out var info))
            {
                throw new IOException("Unable to read file link information.");
            }

            return new FileLinkInfo
            {
                Volume = info.VolumeSerial.ToString("X"),
                FileId = (((ulong)info.IndexHigh << 32) | info.IndexLow).ToString("X"),
                LinkCount = info.Links
            };
        }
    }
}
