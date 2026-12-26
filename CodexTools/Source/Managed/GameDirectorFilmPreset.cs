using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace BannerlordAnimationRender
{
    // Pure, portable data. A preset can choose native resources and shot
    // parameters. It cannot supply executable commands, plugins or output paths.
    [DataContract]
    internal sealed class GameDirectorFilmShot
    {
        [DataMember(IsRequired = true)] internal string Kind { get; private set; }
        [DataMember(IsRequired = true)] internal double Seconds { get; private set; }
        [DataMember(IsRequired = true)] internal float Fov { get; private set; }
        [DataMember(IsRequired = true)] internal float Height { get; private set; }
        [DataMember(IsRequired = true)] internal float Distance { get; private set; }
        [DataMember(IsRequired = true)] internal float Side { get; private set; }
        [DataMember(EmitDefaultValue = false)] internal float[] From { get; private set; }
        [DataMember(EmitDefaultValue = false)] internal float[] To { get; private set; }
        [DataMember(EmitDefaultValue = false)] internal float[] LookAt { get; private set; }
        internal string Title { get { return Kind == "wide" ? "远景" : Kind == "follow" ? "跟拍" : "近景"; } }
        internal void Validate()
        {
            if (From != null || To != null || LookAt != null)
            {
                if (Kind != "wide") throw new ArgumentException("只有远景可以指定独立开场轨迹。");
                foreach (var point in new[] { From, To, LookAt }) GameDirectorScenarioPolicy.CopyPosition(point);
                if (Math.Abs(From[0]-LookAt[0])+Math.Abs(From[1]-LookAt[1]) < 1 ||
                    Math.Abs(To[0]-LookAt[0])+Math.Abs(To[1]-LookAt[1]) < 1) throw new ArgumentException("开场机位应与注视点分开。");
            }
            if (Kind != "wide" && Kind != "follow" && Kind != "clash") throw new ArgumentException("预设镜头类型仅支持 wide、follow 和 clash。");
            if (!(Seconds >= 1 && Seconds <= 60 && Fov >= 25 && Fov <= 100 && Height >= 1 && Height <= 60 &&
                  Distance >= 1 && Distance <= 80 && Side >= -60 && Side <= 60))
                throw new ArgumentException("预设的镜头时长、视野或相机偏移超出范围。");
        }
    }

    [DataContract]
    internal sealed class GameDirectorFilmPreset
    {
        internal const string ResourceName = "BannerlordAnimationRender.SeaRaid.json";
        private const int MaxBytes = 16384;
        [DataMember(IsRequired = true)] internal string Schema { get; private set; }
        [DataMember(IsRequired = true)] internal string Name { get; private set; }
        [DataMember(IsRequired = true)] internal string Scene { get; private set; }
        [DataMember(EmitDefaultValue = false)] internal int WallLevel { get; private set; }
        [DataMember(EmitDefaultValue = false)] internal string BrokenWall { get; private set; }
        [DataMember(EmitDefaultValue = false)] internal float BellSeconds { get; private set; }
        [DataMember(IsRequired = true)] internal int Season { get; private set; }
        [DataMember(IsRequired = true)] internal float TimeOfDay { get; private set; }
        [DataMember(IsRequired = true)] internal float ChargeAt { get; private set; }
        [DataMember(IsRequired = true)] internal GameDirectorBattleSide Attackers { get; private set; }
        [DataMember(IsRequired = true)] internal GameDirectorBattleSide Defenders { get; private set; }
        [DataMember(IsRequired = true)] internal GameDirectorFilmShot[] Shots { get; private set; }
        [DataMember(EmitDefaultValue = false)] internal string[] Ambience { get; private set; }
        internal double Duration { get { return Shots.Sum(s => s.Seconds); } }
        internal string DurationText { get { return Duration.ToString("0.##", CultureInfo.InvariantCulture) + " 秒"; } }
        internal bool Breached { get { return BrokenWall == "right" || BrokenWall == "left" || BrokenWall == "both"; } }
        internal string WallDescription { get { return WallLevel == 0 ? "" : WallLevel + " 级城墙 · " +
            (BrokenWall == "right" ? "右侧破损" : BrokenWall == "left" ? "左侧破损" : BrokenWall == "both" ? "两侧破损" : "完整"); } }
        internal float[] NativeWallHealth()
        {
            // The native handler consumes authored wall segments right to left.
            if (!Breached) return new float[0];
            return new[] { BrokenWall == "left" ? 1f : 0f, BrokenWall == "right" ? 1f : 0f };
        }
        internal string Summary
        {
            get
            {
                return Name + (WallLevel == 0 ? "" : "\n" + WallDescription) + "\n进攻方 " + Attackers.TotalCount + " 人 · 守方 " + Defenders.TotalCount + " 人\n" +
                    DurationText + " · " + Shots.Length + " 个镜头\n" + string.Join(" → ", Shots.Take(4).Select(s => s.Title)) +
                    (Shots.Length > 4 ? "…" : "");
            }
        }

        internal static GameDirectorFilmPreset SeaRaid()
        {
            using (var stream = typeof(GameDirectorFilmPreset).Assembly.GetManifestResourceStream(ResourceName))
            {
                if (stream == null) throw new InvalidOperationException("内置海寇预设缺失，请重新安装导演 Mod。");
                return Read(stream);
            }
        }

        internal static GameDirectorFilmPreset Import(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) ||
                !string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请选择本地 JSON 短片预设。");
            string full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\", StringComparison.Ordinal) || full.IndexOf(':', 2) >= 0 ||
                new DriveInfo(Path.GetPathRoot(full)).DriveType == DriveType.Network)
                throw new ArgumentException("预设需保存到本地磁盘。");
            var file = new FileInfo(full);
            if (!file.Exists) throw new ArgumentException("找不到可读取的本地预设文件。");
            for (var dir = file.Directory; dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) throw new ArgumentException("预设目录不能是链接。");
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0) throw new ArgumentException("预设文件不能是链接。");
            using (var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read)) return Read(stream);
        }

        // Framework's DataContractJsonSerializer can accept a second value
        // after the root object. Check its boundary before reading typed data.
        private static void CheckDocument(string text)
        {
            int start = 0, depth = 0;
            bool quoted = false;
            while (start < text.Length && " \t\r\n".IndexOf(text[start]) >= 0) start++;
            if (start == text.Length || text[start] != '{') throw new SerializationException();
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted && c == '\\') { i++; continue; }
                if (c == '"') { quoted = !quoted; continue; }
                if (quoted) continue;
                if (c == '{') depth++;
                if (c != '}' || --depth != 0) continue;
                while (++i < text.Length)
                    if (" \t\r\n".IndexOf(text[i]) < 0) throw new SerializationException();
                return;
            }
            throw new SerializationException();
        }

        internal static GameDirectorFilmPreset Read(Stream stream)
        {
            if (stream == null || !stream.CanSeek || stream.Length < 2 || stream.Length > MaxBytes)
                throw new ArgumentException("预设文件不能为空，大小上限为 16 KB。");
            try
            {
                // Strict UTF-8. An optional BOM from a Windows text editor is fine.
                byte[] bytes = new byte[(int)stream.Length];
                for (int i = 0, n; i < bytes.Length; i += n)
                {
                    n = stream.Read(bytes, i, bytes.Length - i);
                    if (n <= 0) throw new EndOfStreamException();
                }
                int offset = bytes.Length >= 3 && bytes[0] == 239 && bytes[1] == 187 && bytes[2] == 191 ? 3 : 0;
                var utf8 = new UTF8Encoding(false, true);
                CheckDocument(utf8.GetString(bytes, offset, bytes.Length - offset));
                var limits = new XmlDictionaryReaderQuotas { MaxDepth = 10, MaxStringContentLength = 512,
                    MaxArrayLength = 128, MaxBytesPerRead = 4096, MaxNameTableCharCount = 2048 };
                var serializer = new DataContractJsonSerializer(typeof(GameDirectorFilmPreset),
                    new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 512 });
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(bytes, offset, bytes.Length - offset, utf8, limits, null))
                {
                    var preset = (GameDirectorFilmPreset)serializer.ReadObject(reader);
                    if (preset == null || !reader.EOF && reader.MoveToContent() != XmlNodeType.None)
                        throw new SerializationException();
                    preset.Validate();
                    return preset;
                }
            }
            catch (Exception e) when (e is SerializationException || e is XmlException || e is DecoderFallbackException ||
                e is FormatException || e is OverflowException || e is EndOfStreamException)
            {
                throw new ArgumentException("短片预设格式错误，请使用 UTF-8 JSON，并参照海寇预设填写。", e);
            }
        }

        internal void Validate()
        {
            if (Schema != "BannerlordDirector.Film/1") throw new ArgumentException("不支持此短片预设版本。");
            if (string.IsNullOrWhiteSpace(Name) || Name.Length > 24 || Name.Any(c => !char.IsLetterOrDigit(c) && " -_·".IndexOf(c) < 0))
                throw new ArgumentException("预设名称须为 1 至 24 个文字、数字、空格或常见分隔符。");
            GameDirectorScenarioPolicy.ValidateIdentifier(Scene);
            if (WallLevel < 0 || WallLevel > 3 || (BrokenWall != null && BrokenWall != "none" && !Breached) || Breached && WallLevel == 0)
                throw new ArgumentException("预设城墙等级或破损墙段无效。");
            if (!(BellSeconds >= 0 && BellSeconds <= 10)) throw new ArgumentException("开场钟声时长应在 0 至 10 秒之间。");
            if (!(Season >= 0 && Season <= 3 && TimeOfDay >= 0 && TimeOfDay < 24)) throw new ArgumentException("预设时间或季节无效。");
            foreach (var side in new[] { Attackers, Defenders })
            {
                if (side == null || side.Position == null || side.Troops == null || side.Troops.Any(t => t == null || t.Count > 64))
                    throw new ArgumentException("预设需要双方阵地与兵种。");
                var copy = side.Copy();
                if (copy.TotalCount < 1 || copy.TotalCount > 64 || copy.RowWidth > 12 || copy.Spacing > 3)
                    throw new ArgumentException("每方请设置 1 至 64 人，每排至多 12 人，间距 1 至 3 米。");
            }
            float dx = Attackers.Position[0] - Defenders.Position[0], dy = Attackers.Position[1] - Defenders.Position[1];
            if (dx * dx + dy * dy < 36 || dx * dx + dy * dy > 90000) throw new ArgumentException("阵地间距需为 6 至 300 米。");
            if (Shots == null || Shots.Length == 0 || Shots.Length > 8 || Shots.Any(s => s == null))
                throw new ArgumentException("短片预设需要 1 至 8 个镜头。");
            foreach (var shot in Shots) shot.Validate();
            if (Duration > 180 || !(ChargeAt >= 0 && ChargeAt < Duration))
                throw new ArgumentException("预设总时长最多 180 秒，开战时间应在片内。");
            if (Ambience != null && (Ambience.Length > 3 || Ambience.Distinct(StringComparer.Ordinal).Count() != Ambience.Length ||
                Ambience.Any(id => id == null || !id.StartsWith("event:/mission/ambient/", StringComparison.Ordinal) ||
                id.Length > 120 || id.Skip(7).Any(c => !char.IsLetterOrDigit(c) && "_/-".IndexOf(c) < 0))))
                throw new ArgumentException("预设最多可选 3 个不同的原版场景环境音事件。");
        }

        internal int ShotAt(double elapsed, out double fraction)
        {
            double start = 0;
            for (int i = 0; i < Shots.Length; ++i)
            {
                double end = start + Shots[i].Seconds;
                if (elapsed < end || i == Shots.Length - 1)
                {
                    fraction = Math.Max(0, Math.Min(1, (elapsed - start) / Shots[i].Seconds));
                    return i;
                }
                start = end;
            }
            throw new InvalidOperationException("短片没有镜头。");
        }

        internal GameDirectorScenarioOptions ForScene(GameDirectorScenarioDescriptor descriptor)
        {
            Validate();
            if (descriptor == null || descriptor.SceneName != Scene) throw new ArgumentException("预设地图与场景记录不一致。");
            bool castle = descriptor.Kind == "castle" && descriptor.SupportsSiege && descriptor.SupportsWallLevels;
            if (castle && WallLevel == 0 || !castle && (WallLevel != 0 || descriptor.Kind != "battle" && descriptor.Kind != "village"))
                throw new ArgumentException("短片须选择已声明等级的城堡、村庄中心或野外战场。");
            return new GameDirectorScenarioOptions { SceneName = Scene, Kind = descriptor.Kind, Season = Season,
                TimeOfDay = TimeOfDay, IsSiege = castle, WallLevel = WallLevel, AmbientNpcs = false, AmbientNpcCount = 0, Film = this,
                Attacker = Attackers.Copy(), Defender = Defenders.Copy() };
        }
    }
}
