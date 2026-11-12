using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace BannerlordAnimationRender
{
    [DataContract]
    public sealed class DirectorResourceInfo
    {
        [DataMember(Name = "kind", Order = 1)] public string Kind { get; set; }
        [DataMember(Name = "id", Order = 2)] public string Id { get; set; }
        [DataMember(Name = "name", Order = 3)] public string Name { get; set; }
        [DataMember(Name = "category", Order = 4)] public string Category { get; set; }
        [DataMember(Name = "skeleton", Order = 5)] public string Skeleton { get; set; }

        internal DirectorResourceInfo Clone()
        {
            return new DirectorResourceInfo { Kind = Kind, Id = Id, Name = Name, Category = Category, Skeleton = Skeleton };
        }
    }

    // This object owns only copied strings. Reading pages never accesses game objects.
    public sealed class EditorResourceCatalog
    {
        public const int PageLimit = 256;
        public const int ResourceLimit = 100000;
        private readonly DirectorResourceInfo[] _items;
        public string Revision { get; private set; }
        public string State { get; private set; }
        public string Message { get; private set; }
        public int Total { get; private set; }
        public int Scanned { get; private set; }

        private EditorResourceCatalog(DirectorResourceInfo[] items, string state, string message, int scanned, int total)
        {
            _items = items;
            Revision = Guid.NewGuid().ToString("N");
            State = state;
            Message = BoundMessage(message);
            Total = total < 0 ? items.Length : total;
            Scanned = scanned < 0 ? items.Length : scanned;
            if (Total < 0 || Total > ResourceLimit || Scanned < 0 || Scanned > Total)
                throw new ArgumentOutOfRangeException("total", "Resource progress is out of range.");
        }

        public static EditorResourceCatalog From(IEnumerable<DirectorResourceInfo> items, string state = "ready", string message = "", int scanned = -1, int total = -1)
        {
            if (state != "ready" && state != "loading" && state != "failed") throw new ArgumentException("Unknown catalog state.", "state");
            var copied = new List<DirectorResourceInfo>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            if (items != null)
            {
                foreach (DirectorResourceInfo item in items)
                {
                    if (item == null) throw new ArgumentException("Null resource entry.", "items");
                    ValidateKind(item.Kind);
                    ValidateText(item.Id, "id", false);
                    ValidateText(item.Name, "name", false);
                    ValidateText(item.Category, "category", true);
                    ValidateText(item.Skeleton, "skeleton", true);
                    if (!keys.Add(item.Kind + "\0" + item.Id)) continue;
                    if (copied.Count == ResourceLimit) throw new ArgumentException("Resource catalog exceeds its supported limit.", "items");
                    copied.Add(item.Clone());
                }
            }
            copied.Sort((a, b) =>
            {
                int result = StringComparer.Ordinal.Compare(a.Kind, b.Kind);
                if (result == 0) result = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
                if (result == 0) result = StringComparer.Ordinal.Compare(a.Id, b.Id);
                return result;
            });
            return new EditorResourceCatalog(copied.ToArray(), state, message, scanned, total);
        }

        public static EditorResourceCatalog Loading(int total, int scanned, string message = "正在读取已加载资源。")
        {
            return new EditorResourceCatalog(new DirectorResourceInfo[0], "loading", message, scanned, total);
        }

        public static EditorResourceCatalog Failed(string message, int total = 0, int scanned = 0)
        {
            return new EditorResourceCatalog(new DirectorResourceInfo[0], "failed", message, scanned, total);
        }

        public int Count(string kind, string search = null)
        {
            ValidateQuery(kind, search);
            int count = 0;
            foreach (DirectorResourceInfo item in _items) if (Matches(item, kind, search)) count++;
            return count;
        }

        public DirectorResourceInfo[] GetPage(string kind, int offset, int limit, string search = null)
        {
            ValidateQuery(kind, search);
            if (offset < 0) throw new ArgumentOutOfRangeException("offset");
            if (limit < 1 || limit > PageLimit) throw new ArgumentOutOfRangeException("limit");
            var page = new List<DirectorResourceInfo>(limit);
            int matched = 0;
            foreach (DirectorResourceInfo item in _items)
            {
                if (!Matches(item, kind, search)) continue;
                if (matched++ < offset) continue;
                page.Add(item.Clone());
                if (page.Count == limit) break;
            }
            return page.ToArray();
        }

        // Only needed when a newly completed kind is merged, never on each panel poll.
        public DirectorResourceInfo[] All()
        {
            var copy = new DirectorResourceInfo[_items.Length];
            for (int i = 0; i < copy.Length; i++) copy[i] = _items[i].Clone();
            return copy;
        }

        private static bool Matches(DirectorResourceInfo item, string kind, string search)
        {
            if (!string.IsNullOrEmpty(kind) && item.Kind != kind) return false;
            return string.IsNullOrEmpty(search) || Contains(item.Id, search) || Contains(item.Name, search) || Contains(item.Category, search);
        }
        private static bool Contains(string text, string search) { return text != null && text.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0; }
        private static void ValidateQuery(string kind, string search)
        {
            if (!string.IsNullOrEmpty(kind)) ValidateKind(kind);
            if (search != null && search.Length > 256) throw new ArgumentException("Search text exceeds 256 characters.", "search");
        }
        private static void ValidateKind(string kind)
        {
            if (string.IsNullOrEmpty(kind) || kind.Length > 32) throw new ArgumentException("Invalid resource kind.", "kind");
            foreach (char c in kind) if (!(c >= 'a' && c <= 'z') && c != '_') throw new ArgumentException("Invalid resource kind.", "kind");
        }
        private static void ValidateText(string text, string field, bool optional)
        {
            if (optional && text == null) return;
            if ((!optional && string.IsNullOrWhiteSpace(text)) || (text != null && (text.Length > 256 || text.IndexOf('\0') >= 0)))
                throw new ArgumentException("Invalid resource " + field + ".", field);
        }
        private static string BoundMessage(string text) { return text == null ? "" : text.Substring(0, Math.Min(text.Length, 512)); }
    }
}
