using System;
using System.IO;
using System.Linq;

namespace BannerlordAnimationRender
{
    public static class GameDirectorRecordingPaths
    {
        public static string ValidateRoot(string root, bool probeWrite = false)
        { return ValidateDirectory(root, probeWrite, 180); }
        private static string ValidateDirectory(string root, bool probeWrite, int maximum)
        {
            if (string.IsNullOrWhiteSpace(root) || root.Length > maximum || !Path.IsPathRooted(root) || root.IndexOfAny(new char[] { '\0', '\r', '\n', '"' }) >= 0) throw new ArgumentException("请选择有效的绝对视频存放路径（最多 " + maximum + " 个字符）。");
            if (root.StartsWith("\\\\", StringComparison.Ordinal) || root.StartsWith("\\?\\", StringComparison.Ordinal)) throw new ArgumentException("当前录像只支持本地磁盘文件夹。");
            string full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (full.Length <= 3 || !Directory.Exists(full)) throw new DirectoryNotFoundException("请先选择已有的视频文件夹，不能直接选择磁盘根目录。");
            DirectoryInfo current = new DirectoryInfo(full);
            while (current != null) { if ((current.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("录像路径不能经过链接或重解析目录。"); current = current.Parent; }
            if (probeWrite)
            {
                string probe = Path.Combine(full, ".bar-write-" + Guid.NewGuid().ToString("N"));
                using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) stream.WriteByte(1);
            }
            return full;
        }
        public static string NewSessionDirectory(string root)
        {
            string valid = ValidateRoot(root, true);
            string path = Path.Combine(valid, "BAR_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(path); return path;
        }
        public static string CameraFile(string session, int id, string name)
        {
            string root = ValidateDirectory(session, false, 225); var invalid = Path.GetInvalidFileNameChars();
            string safe = new string((name ?? "camera").Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).Take(60).ToArray()).Trim(' ', '.');
            if (safe.Length == 0) safe = "camera";
            string prefix = "camera_" + id + "_";
            int available = 240 - root.Length - prefix.Length - 5;
            if (available < 1) throw new IOException("录像路径过长，请选择更短的视频文件夹。");
            if (safe.Length > available) safe = safe.Substring(0, available);
            string path = Path.GetFullPath(Path.Combine(root, prefix + safe + ".mp4"));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("视频文件超出录像目录。");
            return path;
        }
    }
}
