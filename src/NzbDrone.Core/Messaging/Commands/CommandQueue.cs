using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace NzbDrone.Core.Messaging.Commands
{
    public class CommandQueue : IEnumerable
    {
        private readonly object _mutex = new object();
        private readonly List<CommandModel> _items;
        private readonly Dictionary<int, DateTime> _lastReplacement = new();

        private readonly Dictionary<int, DateTime> _lastProactive = new();
        private readonly Func<bool> _automaticSearchAllowed;
        private readonly Func<bool> _roundRobin;

        public CommandQueue(Func<bool> automaticSearchAllowed = null, Func<bool> roundRobin = null)
        {
            _items = new List<CommandModel>();
            _automaticSearchAllowed = automaticSearchAllowed ?? (() => true);
            _roundRobin = roundRobin ?? (() => true);
        }

        public int Count => _items.Count;

        public void Add(CommandModel item)
        {
            lock (_mutex)
            {
                _items.Add(item);

                Monitor.PulseAll(_mutex);
            }
        }

        public IEnumerator<CommandModel> GetEnumerator()
        {
            List<CommandModel> copy = null;

            lock (_mutex)
            {
                copy = new List<CommandModel>(_items);
            }

            return copy.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        public List<CommandModel> All()
        {
            List<CommandModel> rval = null;

            lock (_mutex)
            {
                rval = new List<CommandModel>(_items);
            }

            return rval;
        }

        public CommandModel Find(int id)
        {
            return All().FirstOrDefault(q => q.Id == id);
        }

        public void RemoveMany(IEnumerable<CommandModel> commands)
        {
            lock (_mutex)
            {
                foreach (var command in commands)
                {
                    _items.Remove(command);
                }

                Monitor.PulseAll(_mutex);
            }
        }

        public bool RemoveIfQueued(int id)
        {
            var rval = false;

            lock (_mutex)
            {
                var command = _items.FirstOrDefault(q => q.Id == id);

                if (command?.Status == CommandStatus.Queued)
                {
                    _items.Remove(command);
                    rval = true;

                    Monitor.PulseAll(_mutex);
                }
            }

            return rval;
        }

        public List<CommandModel> QueuedOrStarted()
        {
            return All().Where(q => q.Status == CommandStatus.Queued || q.Status == CommandStatus.Started)
                        .ToList();
        }

        public IEnumerable<CommandModel> GetConsumingEnumerable()
        {
            return GetConsumingEnumerable(CancellationToken.None);
        }

        public IEnumerable<CommandModel> GetConsumingEnumerable(CancellationToken cancellationToken)
        {
            cancellationToken.Register(PulseAllConsumers);

            while (!cancellationToken.IsCancellationRequested)
            {
                CommandModel command = null;

                // Connectivity checks may wait on the network. Keep queue reads, new
                // commands, and cancellation responsive while the check is in flight.
                var automaticSearchAllowed = _automaticSearchAllowed();

                lock (_mutex)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    if (!TryGet(out command, automaticSearchAllowed))
                    {
                        Monitor.Wait(_mutex, TimeSpan.FromSeconds(30));
                        continue;
                    }
                }

                if (command != null)
                {
                    yield return command;
                }
            }
        }

        public void PulseAllConsumers()
        {
            // Signal all consumers to reevaluate cancellation token
            lock (_mutex)
            {
                Monitor.PulseAll(_mutex);
            }
        }

        public bool TryGet(out CommandModel item)
        {
            return TryGet(out item, _automaticSearchAllowed());
        }

        private bool TryGet(out CommandModel item, bool automaticSearchAllowed)
        {
            var rval = true;
            item = default(CommandModel);

            lock (_mutex)
            {
                if (_items.Count == 0)
                {
                    rval = false;
                }
                else
                {
                    var startedCommands = _items.Where(c => c.Status == CommandStatus.Started)
                                                .ToList();

                    var exclusiveTypes = startedCommands.Where(x => x.Body.IsTypeExclusive)
                        .Select(x => x.Body.Name)
                        .ToList();

                    var queuedCommands = _items.Where(c => c.Status == CommandStatus.Queued);
                    if (!automaticSearchAllowed)
                    {
                        queuedCommands = queuedCommands.Where(command => !command.Body.IsReplacementSearch && !command.Body.IsProactiveSearch);
                    }

                    if (startedCommands.Any(x => x.Body.RequiresDiskAccess))
                    {
                        queuedCommands = queuedCommands.Where(c => !c.Body.RequiresDiskAccess);
                    }

                    if (startedCommands.Any(x => x.Body.IsTypeExclusive))
                    {
                        queuedCommands = queuedCommands.Where(c => !exclusiveTypes.Any(x => x == c.Body.Name));
                    }

                    if (startedCommands.Any(x => x.Body.IsLongRunning))
                    {
                        queuedCommands = queuedCommands.Where(c => !c.Body.IsExclusive);
                    }

                    var replacementPending = _items.Any(command => command.Body.IsReplacementSearch &&
                        command.Status is CommandStatus.Queued or CommandStatus.Started);
                    var searchRunning = startedCommands.Any(command => command.Body.IsReplacementSearch || command.Body.IsProactiveSearch);
                    if (replacementPending || searchRunning)
                    {
                        queuedCommands = queuedCommands.Where(command => !command.Body.IsProactiveSearch);
                    }

                    if (searchRunning)
                    {
                        queuedCommands = queuedCommands.Where(command => !command.Body.IsReplacementSearch);
                    }

                    // Replacements share the durable native queue and take priority over every
                    // proactive schedule. Rotate media kinds instead of draining one backlog first.
                    var localItem = queuedCommands.OrderByDescending(command => command.Priority)
                        .ThenBy(command => command.QueuedAt)
                        .FirstOrDefault();
                    if (localItem?.Body.IsReplacementSearch == true)
                    {
                        var priority = localItem.Priority;
                        localItem = queuedCommands.Where(command => command.Body.IsReplacementSearch && command.Priority == priority)
                            .OrderBy(command => _lastReplacement.GetValueOrDefault(command.Body.ReplacementMediaKind, DateTime.MinValue))
                            .ThenBy(command => command.QueuedAt)
                            .First();
                    }

                    if (localItem?.Body.IsProactiveSearch == true && _roundRobin())
                    {
                        var priority = localItem.Priority;
                        localItem = queuedCommands.Where(command => command.Body.IsProactiveSearch && command.Priority == priority)
                            .OrderBy(command => _lastProactive.GetValueOrDefault(command.Body.ProactiveMediaKind, DateTime.MinValue))
                            .ThenBy(command => command.QueuedAt)
                            .First();
                    }

                    // Nothing queued that meets the requirements
                    if (localItem == null)
                    {
                        rval = false;
                    }

                    // If any executing command is exclusive don't want return another command until it completes.
                    else if (startedCommands.Any(c => c.Body.IsExclusive))
                    {
                        rval = false;
                    }

                    // If the next command to execute is exclusive wait for executing commands to complete.
                    // This will prevent other tasks from starting so the exclusive task executes in the order it should.
                    else if (localItem.Body.IsExclusive && startedCommands.Any())
                    {
                        rval = false;
                    }

                    // A command ready to execute
                    else
                    {
                        localItem.StartedAt = DateTime.UtcNow;
                        localItem.Status = CommandStatus.Started;
                        if (localItem.Body.IsReplacementSearch)
                        {
                            _lastReplacement[localItem.Body.ReplacementMediaKind] = localItem.StartedAt.Value;
                        }

                        if (localItem.Body.IsProactiveSearch)
                        {
                            _lastProactive[localItem.Body.ProactiveMediaKind] = localItem.StartedAt.Value;
                        }

                        item = localItem;
                    }
                }
            }

            return rval;
        }
    }
}
