using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.Hygiene
{
    // Missing media kinds inherit the global list. An explicit disabled entry
    // opts that media kind out without weakening the other kinds' policies.
    public class HygieneContentMediaPolicy
    {
        public int MediaKind { get; set; }
        public bool Enabled { get; set; } = true;
        public string Patterns { get; set; } = string.Empty;
        public string PatternSource { get; set; } = string.Empty;
        public string ListType { get; set; } = "blocklist";

        public static List<HygieneContentMediaPolicy> Read(IConfigService config)
        {
            var policies = string.IsNullOrWhiteSpace(config.HygieneContentMediaPolicies)
                ? new List<HygieneContentMediaPolicy>()
                : STJson.Deserialize<List<HygieneContentMediaPolicy>>(config.HygieneContentMediaPolicies);
            Validate(policies);
            return policies;
        }

        public static void Validate(List<HygieneContentMediaPolicy> policies)
        {
            if (policies == null || policies.Count > 3 || policies.Any(policy => policy == null || policy.MediaKind is < 1 or > 3) ||
                policies.Select(policy => policy.MediaKind).Distinct().Count() != policies.Count)
            {
                throw new ArgumentException("Choose at most one content policy for each media kind.");
            }

            foreach (var policy in policies)
            {
                if (policy.Patterns?.Length > 100000 || policy.PatternSource?.Length > 4096)
                {
                    throw new ArgumentException("Content patterns or source are too long.");
                }

                HygieneListSource.Validate(policy.PatternSource);
                HygieneContentPolicy.Validate(policy.Patterns, policy.ListType, policy.Enabled && string.IsNullOrWhiteSpace(policy.PatternSource));
            }
        }
    }
}
