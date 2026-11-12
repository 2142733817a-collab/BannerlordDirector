using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Runtime.Serialization;
using System.Text;
using System.Windows.Forms;

namespace BannerlordAnimationRender
{
    [DataContract]
    internal sealed class GameDirectorOutputPreference
    {
        [DataMember] public int Version { get; set; } = 1;
        [DataMember] public string Directory { get; set; }
    }

    internal sealed class GameDirectorOutputPreferenceStore
    {
        private readonly string _file;
        internal GameDirectorOutputPreferenceStore(string file) { _file = Path.GetFullPath(file); }
        internal string Read()
        {
            if (!File.Exists(_file)) return null;
            ValidateParents();
            var info = new FileInfo(_file);
            if (info.Length > 4096 || (info.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("视频目录偏好文件无效。");
            var data = GameDirectorProjectStorage.Deserialize<GameDirectorOutputPreference>(File.ReadAllText(_file, Encoding.UTF8));
            return data != null && data.Version == 1 ? data.Directory : null;
        }
        private void ValidateParents()
        {
            for (var current = new DirectoryInfo(Path.GetDirectoryName(_file)); current != null; current = current.Parent)
                if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("偏好文件路径不能经过链接目录。");
            if (File.Exists(_file) && (File.GetAttributes(_file) & FileAttributes.ReparsePoint) != 0) throw new IOException("偏好文件不能是链接。");
        }
        internal void Write(string directory)
        {
            ValidateParents(); Directory.CreateDirectory(Path.GetDirectoryName(_file)); ValidateParents();
            string temp = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(GameDirectorProjectStorage.Serialize(new GameDirectorOutputPreference { Directory = directory }));
                    stream.Write(bytes, 0, bytes.Length); stream.Flush(true);
                }
                if (File.Exists(_file)) File.Replace(temp, _file, null); else File.Move(temp, _file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    // Only the user's confirmed preference is restored; plans never change it.
    public static class GameDirectorProjectStorage
    {
        private static string _videoDirectory;
        private static bool _outputConfirmed;
        internal static GameDirectorOutputPreferenceStore PreferenceStore = new GameDirectorOutputPreferenceStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Mount and Blade II Bannerlord", "Configs", "BannerlordDirector", "preferences.json"));
        private static GameDirectorOutputPreferenceStore _loadedStore;
        private static void EnsurePreferenceLoaded()
        {
            if (ReferenceEquals(_loadedStore, PreferenceStore)) return;
            _loadedStore = PreferenceStore; _videoDirectory = null; _outputConfirmed = false;
            try
            {
                string saved = PreferenceStore.Read();
                if (string.IsNullOrWhiteSpace(saved)) return;
                // Loading does not recreate a missing drive/folder or trust a
                // moved link. Ask again only when the saved destination fails.
                _videoDirectory = GameDirectorRecordingPaths.ValidateRoot(saved, true); _outputConfirmed = true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (SerializationException) { }
        }
        public static string VideoDirectory { get { EnsurePreferenceLoaded(); return _videoDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Bannerlord Director"); } }
        public static bool OutputConfirmed { get { EnsurePreferenceLoaded(); return _outputConfirmed; } }
        public static string ConfirmOutput(string directory)
        {
            EnsurePreferenceLoaded();
            if (string.IsNullOrWhiteSpace(directory) || directory.Length > 240 || !Path.IsPathRooted(directory)) throw new ArgumentException("请选择完整的视频文件夹路径。");
            foreach (char c in directory) if (char.IsControl(c)) throw new ArgumentException("文件夹路径含控制字符。");
            string full = Path.GetFullPath(directory);
            if (full.StartsWith("\\\\", StringComparison.Ordinal) || full.Length > 180 || full.TrimEnd(Path.DirectorySeparatorChar).Length <= 3) throw new ArgumentException("请选择较短的本地文件夹路径，不能选择网络目录或磁盘根目录。");
            for (DirectoryInfo current = new DirectoryInfo(full); current != null; current = current.Parent) if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0) throw new ArgumentException("视频路径不能经过链接目录。");
            if (File.Exists(full)) throw new ArgumentException("所选位置是文件，请选择文件夹。");
            Directory.CreateDirectory(full);
            full = GameDirectorRecordingPaths.ValidateRoot(full, false);
            string probe = Path.Combine(full, ".bar-write-check-" + Guid.NewGuid().ToString("N"));
            try { using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.WriteByte(0); }
            finally { if (File.Exists(probe)) File.Delete(probe); }
            PreferenceStore.Write(full);
            _videoDirectory = full; _outputConfirmed = true; return full;
        }
        public static string BrowseOutput(string current)
        {
            string result = current;
            // The game can run its UI callback on an MTA thread. The modal native
            // folder picker needs STA; no engine calls are made on that thread.
            Exception failure = null;
            var thread = new System.Threading.Thread(() => {
                try { using (var picker = new FolderBrowserDialog { Description = "选择骑砍导演视频存放位置", SelectedPath = current ?? VideoDirectory, ShowNewFolderButton = true })
                    if (picker.ShowDialog() == DialogResult.OK) result = picker.SelectedPath; }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA); thread.Start(); thread.Join();
            if (failure != null) throw new InvalidOperationException("无法打开文件夹选择器。", failure);
            return result;
        }
        internal static string Serialize<T>(T value)
        {
            using (var stream = new MemoryStream()) { new DataContractJsonSerializer(value == null ? typeof(T) : value.GetType()).WriteObject(stream, value); return Encoding.UTF8.GetString(stream.ToArray()); }
        }
        internal static T Deserialize<T>(string json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 32768) throw new ArgumentException("配置内容缺失或过长。");
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json))) return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }
    }
}
