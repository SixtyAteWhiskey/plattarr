using System.Numerics;
using Newtonsoft.Json;

namespace NzbDrone.Core.Download.Clients.QBittorrent
{
    // torrent properties from the list returned by /query/torrents
    public class QBittorrentTorrent
    {
        public string Hash { get; set; } // Torrent hash

        public string Name { get; set; } // Torrent name

        public long Size { get; set; } // Torrent size (bytes)

        public double Progress { get; set; } // Torrent progress (%/100)

        [JsonProperty(PropertyName = "dlspeed")]
        public long DownloadSpeed { get; set; } // Current download speed (bytes per second)

        public BigInteger Eta { get; set; } // Torrent ETA (seconds) (QBit contains a bug exceeding ulong limits)

        public string State { get; set; } // Torrent state. See possible values here below

        public string Label { get; set; } // Label of the torrent
        public string Category { get; set; } // Category of the torrent (3.3.5+)
        public string Tags { get; set; }
        public string Tracker { get; set; }

        [JsonProperty("private")]
        public bool? IsPrivate { get; set; }

        [JsonProperty("num_complete")]
        public int? Seeders { get; set; }

        [JsonProperty(PropertyName = "save_path")]
        public string SavePath { get; set; } // Torrent save path

        [JsonProperty(PropertyName = "content_path")]
        public string ContentPath { get; set; } // Torrent save path

        public float Ratio { get; set; } // Torrent share ratio

        [JsonProperty(PropertyName = "ratio_limit")] // Per torrent seeding ratio limit (-2 = use global, -1 = unlimited)
        public float RatioLimit { get; set; } = -2;

        [JsonProperty(PropertyName = "seeding_time")]
        public long? SeedingTime { get; set; } // Torrent seeding time (in seconds, not provided by the list api)

        [JsonProperty(PropertyName = "seeding_time_limit")] // Per torrent seeding time limit (-2 = use global, -1 = unlimited)
        public long SeedingTimeLimit { get; set; } = -2;

        [JsonProperty(PropertyName = "inactive_seeding_time_limit")] // Per torrent inactive seeding time limit (-2 = use global, -1 = unlimited)
        public long InactiveSeedingTimeLimit { get; set; } = -2;

        [JsonProperty(PropertyName = "last_activity")] // Timestamp in unix seconds when a chunk was last downloaded/uploaded
        public long LastActivity { get; set; }
    }

    public class QBittorrentTracker
    {
        public string Url { get; set; }
        public int Status { get; set; }
        public string Msg { get; set; }
    }

    public class QBittorrentTorrentProperties
    {
        [JsonProperty("is_private")]
        public bool? IsPrivate { get; set; }

        [JsonProperty("private")]
        public bool? Private { get; set; }

        public string Hash { get; set; } // Torrent hash

        [JsonProperty(PropertyName = "save_path")]
        public string SavePath { get; set; }

        [JsonProperty(PropertyName = "seeding_time")]
        public long? SeedingTime { get; set; } // Torrent seeding time (in seconds)
    }

    public class QBittorrentTorrentFile
    {
        public string Name { get; set; }
        public int? Index { get; set; }
        public int Priority { get; set; }
    }
}
