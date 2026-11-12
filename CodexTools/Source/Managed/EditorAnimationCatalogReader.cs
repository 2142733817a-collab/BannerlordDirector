using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    // Advance belongs exclusively to the registered scene's editor tick.
    // In particular the native string bridge uses Managed.ReturnValueFromEngine.
    public sealed class EditorAnimationCatalogReader
    {
        private Func<int> _count;
        private Func<int, string> _name;
        private readonly int _batchSize;
        private readonly Func<long> _timestamp;
        private readonly long _frequency;
        private readonly List<DirectorResourceInfo> _items = new List<DirectorResourceInfo>();
        private EditorResourceCatalog _snapshot = EditorResourceCatalog.Loading(0, 0, "等待场景读取动作目录。");
        private int _threadId;
        private int _total;
        private int _next;
        private bool _started;

        public EditorAnimationCatalogReader()
        {
            _batchSize = 64;
            _timestamp = Stopwatch.GetTimestamp;
            _frequency = Stopwatch.Frequency;
        }

        internal EditorAnimationCatalogReader(Func<int> count, Func<int, string> name, int batchSize = 64, Func<long> timestamp = null, long timestampFrequency = 0)
        {
            if (count == null || name == null) throw new ArgumentNullException("count");
            if (batchSize < 1 || batchSize > 128) throw new ArgumentOutOfRangeException("batchSize");
            if (timestamp != null && timestampFrequency <= 0) throw new ArgumentOutOfRangeException("timestampFrequency");
            _count = count;
            _name = name;
            _batchSize = batchSize;
            _timestamp = timestamp ?? Stopwatch.GetTimestamp;
            _frequency = timestamp == null ? Stopwatch.Frequency : timestampFrequency;
        }

        public EditorResourceCatalog Snapshot { get { return _snapshot; } }

        public EditorResourceCatalog Advance()
        {
            if (_snapshot.State != "loading") return _snapshot;
            int thread = Thread.CurrentThread.ManagedThreadId;
            if (_threadId == 0) _threadId = thread;
            if (_threadId != thread) return Fail("动作目录读取线程发生变化，已停止读取；请刷新目录。");
            try
            {
                long start = _timestamp();
                if (!_started)
                {
                    if (_count == null) BindExactBridge();
                    _total = _count();
                    if (_total < 0 || _total > EditorResourceCatalog.ResourceLimit) return Fail("引擎动作数量超出支持范围。");
                    _started = true;
                }
                int read = 0;
                while (_next < _total && read < _batchSize)
                {
                    // Always make one step; the budget limits further engine calls.
                    if (read > 0 && ElapsedMilliseconds(start, _timestamp()) >= 4.0) break;
                    string id = _name(_next);
                    if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || id.IndexOf('\0') >= 0)
                        return Fail("动作名称读取失败（索引 " + _next + "）；请刷新目录或查看日志。");
                    _items.Add(new DirectorResourceInfo { Kind = "animation", Id = id, Name = id });
                    _next++;
                    read++;
                }
                if (_next == _total)
                {
                    if (_count() != _total) return Fail("读取期间动作资源数量发生变化，请刷新目录。");
                    _snapshot = EditorResourceCatalog.From(_items, "ready", "动作目录已从当前引擎注册表读取。", _items.Count, _items.Count);
                    _items.Clear();
                }
                else _snapshot = EditorResourceCatalog.Loading(_total, _next, "正在读取当前引擎动作目录。");
            }
            catch (Exception ex)
            {
                var invocation = ex as TargetInvocationException;
                if (invocation != null && invocation.InnerException != null) ex = invocation.InnerException;
                return Fail("动作目录读取失败：" + ex.Message);
            }
            return _snapshot;
        }

        private double ElapsedMilliseconds(long start, long current) { return (current - start) * 1000.0 / _frequency; }
        private EditorResourceCatalog Fail(string message)
        {
            _items.Clear();
            _snapshot = EditorResourceCatalog.Failed(message, Math.Max(0, Math.Min(_total, EditorResourceCatalog.ResourceLimit)), _next);
            return _snapshot;
        }

        private void BindExactBridge()
        {
            Assembly assembly = typeof(MBAnimation).Assembly;
            Type api = assembly.GetType("TaleWorlds.MountAndBlade.MBAPI", false);
            Type contract = assembly.GetType("TaleWorlds.MountAndBlade.IMBAnimation", false);
            if (api == null || contract == null || !contract.IsInterface) throw new NotSupportedException("当前版本缺少动作目录接口。");
            FieldInfo field = api.GetField("IMBAnimation", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo method = contract.GetMethod("GetIDWithIndex", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(int) }, null);
            if (field == null || !field.IsStatic || field.FieldType != contract || method == null || method.IsStatic || method.ReturnType != typeof(string))
                throw new NotSupportedException("当前版本的动作目录接口签名不匹配。");
            object bridge = field.GetValue(null);
            if (bridge == null || !contract.IsInstanceOfType(bridge)) throw new InvalidOperationException("引擎动作接口尚未初始化，请稍后刷新目录。");
            _count = MBAnimation.GetNumAnimations;
            _name = index => (string)method.Invoke(bridge, new object[] { index });
        }
    }
}
