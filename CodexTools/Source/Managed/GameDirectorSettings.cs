using System;
using System.IO;
using System.Runtime.Serialization;

namespace BannerlordAnimationRender
{
    [DataContract]
    internal sealed class GameDirectorSettings
    {
        [DataMember(IsRequired = true)] public int Version { get; set; } = 1;
        [DataMember(IsRequired = true)] public GameDirectorDefaultValues Values { get; set; }
    }

    internal static class GameDirectorDefaults
    {
        private static readonly object Gate = new object();
        private static GameDirectorDefaultValues _current;
        private static GameDirectorPreferenceFile _loaded;
        internal static GameDirectorPreferenceFile Store = new GameDirectorPreferenceFile(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Mount and Blade II Bannerlord",
            "Configs", "BannerlordDirector", "director.json"));

        // No disk I/O per frame. A malformed or inaccessible file must not
        // prevent the module from loading, including its diagnostic logger.
        internal static GameDirectorDefaultValues Read()
        {
            lock (Gate)
            {
                if (_current == null || _loaded != Store)
                {
                    GameDirectorSettings data = null;
                    try { data = Store.ReadJson<GameDirectorSettings>(); }
                    catch (Exception) { /* Using safe defaults. Logging here would recurse. */ }
                    _current = GameDirectorSettingsPolicy.Normalize(data != null && data.Version == 1 ? data.Values : null);
                    _loaded = Store;
                }
                return _current;
            }
        }

        internal static void Save(GameDirectorDefaultValues values)
        {
            lock (Gate)
            {
                var snapshot = GameDirectorSettingsPolicy.Normalize(values);
                Store.WriteJson(new GameDirectorSettings { Values = snapshot });
                _loaded = Store;
                _current = snapshot;
            }
        }
    }
}
