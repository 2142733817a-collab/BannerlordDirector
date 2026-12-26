using System;
using System.IO;
using System.Security;
using System.Xml;

namespace BannerlordAnimationRender
{
    // Native scene lookup and the engine's scene-ID helper only check the
    // path/header. A broken byte run much later can stall the native loader.
    // Validate only the selected variant, before giving up the current UI.
    internal sealed class GameDirectorSceneFile
    {
        private readonly string _path;
        private readonly long _length;
        private readonly DateTime _modified;
        internal string SceneName { get; private set; }

        private GameDirectorSceneFile(string scene, FileInfo file)
        {
            SceneName = scene;
            _path = file.FullName;
            _length = file.Length;
            _modified = file.LastWriteTimeUtc;
        }

        internal static GameDirectorSceneFile Inspect(string scene, string path, GameDirectorSceneFile previous = null)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new InvalidOperationException(scene + " · 找不到场景文件，请检查对应模块。");
            try
            {
                var file = new FileInfo(path);
                // Re-resolve just before OpenNew. Reuse only this launch's
                // successful check, never a stale failure after a file repair.
                if (previous != null && previous.SceneName == scene &&
                    string.Equals(previous._path, file.FullName, StringComparison.OrdinalIgnoreCase) &&
                    previous._length == file.Length && previous._modified == file.LastWriteTimeUtc)
                    return previous;

                using (var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read,
                    65536, FileOptions.SequentialScan))
                {
                    var settings = new XmlReaderSettings {
                        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = true,
                        IgnoreComments = true, IgnoreWhitespace = true, ConformanceLevel = ConformanceLevel.Document
                    };
                    // Feed bytes directly to XmlReader. A default StreamReader
                    // may replace invalid UTF-8 with U+FFFD before validation.
                    using (var reader = XmlReader.Create(input, settings))
                    {
                        if (reader.MoveToContent() != XmlNodeType.Element || reader.Name != "scene")
                            throw new XmlException("Expected a scene document.");
                        while (reader.Read()) { }
                    }
                    return new GameDirectorSceneFile(scene, file);
                }
            }
            catch (XmlException error)
            {
                string location = error.LineNumber > 0 ? "（第 " + error.LineNumber + " 行）" : "";
                throw new InvalidOperationException(scene + " · 场景文件损坏" + location + "，请换图或校验游戏文件。", error);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is SecurityException || error is ArgumentException || error is NotSupportedException)
            {
                throw new InvalidOperationException(scene + " · 无法读取场景文件，请检查文件或换图。", error);
            }
        }
    }
}
