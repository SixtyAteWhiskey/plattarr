using System;
using System.Collections.Generic;
using NzbDrone.Core.Hygiene;

namespace NzbDrone.Core.Modules
{
    public interface IHygieneSearchSource
    {
        MediaKind Kind { get; }
        List<HygieneSearchCandidate> Candidates(HygieneSearchPolicy policy, DateTime now);
        int Search(HygieneSearchPolicy policy, HygieneSearchCandidate candidate);
        void Record(HygieneSearchAttempt attempt, int total, int eligible);
    }
}
