using System;
using System.IO;

namespace FileManagerTool.Services
{
    public sealed class AppPaths
    {
        public string Root { get; }
        public string Data { get; }
        public string State { get; }
        public string Cache { get; }
        public string Database => Path.Combine(State, "library.sqlite");

        public AppPaths(string root)
        {
            Root = Path.GetFullPath(root);
            Data = Path.Combine(Root, "data");
            State = Path.Combine(Root, "state");
            Cache = Path.Combine(Root, "cache");
        }

        public void Initialize()
        {
            Directory.CreateDirectory(Data);
            Directory.CreateDirectory(State);
            Directory.CreateDirectory(Cache);
        }

        public string GroupDirectory(string groupId)
        {
            Guid.ParseExact(groupId, "N");
            // Stable IDs retain file locations when groups are renamed or nested differently.
            string directory = Path.Combine(Data, groupId);
            Directory.CreateDirectory(directory);
            return directory;
        }
    }
}
