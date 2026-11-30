using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Dapper;
using FluentMigrator;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.Migration.Framework;
using NzbDrone.Core.Download;

namespace NzbDrone.Core.Hygiene
{
    public class HygieneClientHealth
    {
        public int Id { get; set; }
        public string Type { get; set; }
        public bool? Available { get; set; }
        public bool? NetworkConnected { get; set; }
        public DateTime? LastChecked { get; set; }
        public double? ResponseTimeMs { get; set; }
        public string Status { get; set; }
    }

    public interface IHygieneClientHealthCache
    {
        void Record(int id, bool available, double elapsedMs);
        void RecordNetwork(int id, bool connected);
        HygieneClientHealth Read(int id);
    }

    public class HygieneClientHealthCache : IHygieneClientHealthCache
    {
        private readonly ConcurrentDictionary<int, HygieneClientHealth> _clients = new();

        public void Record(int id, bool available, double elapsedMs)
        {
            _clients.AddOrUpdate(id,
                new HygieneClientHealth { Id = id, Available = available, LastChecked = DateTime.UtcNow, ResponseTimeMs = elapsedMs },
                (_, old) => new HygieneClientHealth { Id = id, Available = available, NetworkConnected = old.NetworkConnected, LastChecked = DateTime.UtcNow, ResponseTimeMs = elapsedMs });
        }

        public void RecordNetwork(int id, bool connected)
        {
            _clients.AddOrUpdate(id,
                new HygieneClientHealth { Id = id, NetworkConnected = connected },
                (_, old) => new HygieneClientHealth { Id = id, Available = old.Available, NetworkConnected = connected, LastChecked = old.LastChecked, ResponseTimeMs = old.ResponseTimeMs });
        }

        public HygieneClientHealth Read(int id) => _clients.GetValueOrDefault(id);
    }

    public class HygieneHealthSnapshot
    {
        public bool Ready { get; set; }
        public string Database { get; set; }
        public string FileSystem { get; set; }
        public bool InternetUnavailable { get; set; }
        public DateTime CheckedAt { get; set; }
        public List<HygieneClientHealth> DownloadClients { get; set; } = new();
    }

    public interface IHygieneHealthService
    {
        HygieneHealthSnapshot Snapshot();
    }

    public class HygieneHealthService : IHygieneHealthService
    {
        private static readonly long LatestMigration = typeof(NzbDroneMigrationBase).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(NzbDroneMigrationBase)))
            .Select(type => type.GetCustomAttribute<MigrationAttribute>()?.Version ?? 0).Max();
        private readonly IMainDatabase _database;
        private readonly IAppFolderInfo _folders;
        private readonly IProvideDownloadClient _clients;
        private readonly IHygieneClientHealthCache _clientHealth;
        private readonly IHygieneConnectivityService _connectivity;
        private readonly object _gate = new();
        private HygieneHealthSnapshot _snapshot;

        public HygieneHealthService(IMainDatabase database, IAppFolderInfo folders, IProvideDownloadClient clients, IHygieneClientHealthCache clientHealth, IHygieneConnectivityService connectivity)
        {
            _database = database;
            _folders = folders;
            _clients = clients;
            _clientHealth = clientHealth;
            _connectivity = connectivity;
        }

        public HygieneHealthSnapshot Snapshot()
        {
            lock (_gate)
            {
                if (_snapshot != null && DateTime.UtcNow - _snapshot.CheckedAt < TimeSpan.FromSeconds(5))
                {
                    return _snapshot;
                }

                var result = new HygieneHealthSnapshot { CheckedAt = DateTime.UtcNow, Database = "ready", FileSystem = "ready" };
                try
                {
                    using var connection = _database.OpenConnection();
                    connection.ExecuteScalar<int>("SELECT 1");
                    if (_database.Migration > LatestMigration)
                    {
                        result.Database = "newer-schema";
                    }
                }
                catch (Exception)
                {
                    result.Database = "unavailable";
                }

                try
                {
                    foreach (var folder in new[] { _folders.AppDataFolder, _folders.StartUpFolder }.Distinct())
                    {
                        using var entries = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
                        entries.MoveNext();
                    }
                }
                catch (Exception)
                {
                    result.FileSystem = "unavailable";
                }

                foreach (var client in _clients.GetDownloadClients())
                {
                    var observed = _clientHealth.Read(client.Definition.Id);
                    var recent = observed?.LastChecked > DateTime.UtcNow.AddDays(-1);
                    var available = recent ? observed.Available : null;
                    var network = observed?.NetworkConnected;
                    var status = available == false || network == false ? "unavailable" :
                        available == true && (client is not IDownloadClientConnectionStatus || network.HasValue) ? "ready" : "not-yet-checked";
                    result.DownloadClients.Add(new HygieneClientHealth
                    {
                        Id = client.Definition.Id, Type = client.Name, Available = available,
                        NetworkConnected = network, LastChecked = observed?.LastChecked, ResponseTimeMs = observed?.ResponseTimeMs, Status = status
                    });
                }

                result.InternetUnavailable = _connectivity.IsUnavailable();
                result.Ready = result.Database == "ready" && result.FileSystem == "ready" && !result.InternetUnavailable &&
                    result.DownloadClients.All(client => client.Status == "ready");
                _snapshot = result;
                return result;
            }
        }
    }
}
