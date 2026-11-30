using System.Collections.Generic;

namespace NzbDrone.Core.Modules
{
    public interface ILibraryRootSource
    {
        IEnumerable<string> GetLibraryRoots();
    }
}
