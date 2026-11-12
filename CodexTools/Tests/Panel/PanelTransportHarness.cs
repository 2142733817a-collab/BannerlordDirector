using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using BannerlordAnimationRender;

#if PANEL_TRANSPORT_PROBE
namespace BannerlordAnimationRender
{
    // Controlled file-only dependency compiled with the unchanged production
    // transport. This is never included in the runtime project or real-service
    // test executable. It observes whether precondition failures reach a write.
    internal static class RenderPanelService
    {
        internal static int Calls;
        internal static string Response;
        internal static bool Throw;
        internal static string EffectPath;
        internal static string Handle(string request, string gameRoot)
        {
            Calls++;
            if (Throw) throw new InvalidOperationException("受控服务异常");
            if (EffectPath != null) File.AppendAllText(EffectPath, "one action\n", Encoding.UTF8);
            return Response;
        }
    }
}
#endif

internal static class PanelTransportHarness
{
    [DataContract] private sealed class CheckEntry
    {
        [DataMember] public string Name;
        [DataMember] public bool Passed;
        [DataMember] public string Detail;
    }
    [DataContract] private sealed class Result
    {
        [DataMember] public string Mode;
        [DataMember] public string CreatedUtc = DateTimeOffset.UtcNow.ToString("O");
        [DataMember] public bool NativeOrGameAssemblyLoaded;
        [DataMember] public bool QtUiVerified = false;
        [DataMember] public int FixedCapacityChars = PanelDataTransport.Capacity;
        [DataMember] public List<CheckEntry> Checks = new List<CheckEntry>();
        [DataMember] public string[] Limitations = new[] {
            "Only isolated pure managed transport/service code is executed; production game assembly is not loaded.",
            "Buffers are valid allocations owned by the harness; arbitrary nonzero invalid pointers are outside this contract.",
            "UTF16 copy is tested; actual reverse-PInvoke thunk and Qt GUI are not executed.",
            "No response sizing probe or retry is performed for any request." };
    }
    [DataContract] private sealed class BusinessResponse
    {
        [DataMember(Name = "ok")] public bool Ok { get; set; }
    }
    private static readonly Result Report = new Result();
    private static void Check(string name, bool condition, string detail)
    {
        Report.Checks.Add(new CheckEntry { Name = name, Passed = condition, Detail = detail });
        Console.WriteLine((condition ? "PASS " : "FAIL ") + name + ": " + detail);
    }

    private sealed class Buffer : IDisposable
    {
        private const int Guard = 8;
        private const short Sentinel = 0x5A3C;
        private readonly IntPtr _allocation;
        internal readonly IntPtr Output;
        internal Buffer()
        {
            _allocation = Marshal.AllocHGlobal((PanelDataTransport.Capacity + Guard * 2) * 2);
            Output = IntPtr.Add(_allocation, Guard * 2);
            Reset();
        }
        internal void Reset()
        {
            for (int i = 0; i < PanelDataTransport.Capacity + Guard * 2; ++i)
                Marshal.WriteInt16(_allocation, i * 2, Sentinel);
        }
        internal bool AllUnchanged()
        {
            return TailUnchanged(-1);
        }
        internal bool TailUnchanged(int lastWrittenIndex)
        {
            for (int i = 0; i < Guard; ++i) if (Marshal.ReadInt16(_allocation, i * 2) != Sentinel) return false;
            for (int i = lastWrittenIndex + 1; i < PanelDataTransport.Capacity + Guard; ++i)
                if (Marshal.ReadInt16(Output, i * 2) != Sentinel) return false;
            return true;
        }
        internal bool FirstIsNul { get { return Marshal.ReadInt16(Output) == 0; } }
        internal bool NulAt(int index) { return Marshal.ReadInt16(Output, index * 2) == 0; }
        internal string Read() { return Marshal.PtrToStringUni(Output); }
        public void Dispose() { Marshal.FreeHGlobal(_allocation); }
    }

#if PANEL_TRANSPORT_PROBE
    private static void RunProbe(string reportDirectory)
    {
        Report.Mode = "production_transport_with_controlled_file_service_probe";
        string effect = Path.Combine(reportDirectory, "effect-" + Guid.NewGuid().ToString("N") + ".txt");
        RenderPanelService.Response = "{\"ok\":true,\"message\":\"中文路径 🎥\"}";
        RenderPanelService.EffectPath = effect;
        using (var buffer = new Buffer())
        {
            foreach (int capacity in new[] { -1, 0, 1, PanelDataTransport.Capacity - 1, PanelDataTransport.Capacity + 1, int.MaxValue })
            {
                buffer.Reset();
                int previousCalls = RenderPanelService.Calls;
                int code = PanelDataTransport.Dispatch("{\"action\":\"save_task\"}", buffer.Output, capacity, reportDirectory);
                Check("bad_capacity_" + capacity, code == 0 && RenderPanelService.Calls == previousCalls && buffer.AllUnchanged() && !File.Exists(effect), "rejected before file-service call; output untouched");
            }
            int calls = RenderPanelService.Calls;
            Check("null_pointer", PanelDataTransport.Dispatch("{}", IntPtr.Zero, PanelDataTransport.Capacity, reportDirectory) == 0 && RenderPanelService.Calls == calls, "no service invocation");
            foreach (string request in new[] { null, string.Empty, new string('x', PanelDataTransport.MaxRequestChars + 1) })
            {
                buffer.Reset();
                calls = RenderPanelService.Calls;
                int code = PanelDataTransport.Dispatch(request, buffer.Output, PanelDataTransport.Capacity, reportDirectory);
                Check("invalid_request_" + (request == null ? "null" : request.Length.ToString()), code == 0 && RenderPanelService.Calls == calls && buffer.FirstIsNul && buffer.TailUnchanged(0) && !File.Exists(effect), "only first wchar cleared; no file action");
            }
            buffer.Reset();
            calls = RenderPanelService.Calls;
            int validCode = PanelDataTransport.Dispatch("{\"action\":\"save_task\"}", buffer.Output, PanelDataTransport.Capacity, reportDirectory);
            string expected = RenderPanelService.Response;
            Check("valid_request_once", validCode == 1 && RenderPanelService.Calls == calls + 1 && File.ReadAllLines(effect).Length == 1, "one request, one file action, no probe/retry");
            Check("utf16_response", buffer.Read() == expected && Marshal.PtrToStringUni(buffer.Output, expected.Length) == expected, "Chinese and surrogate-pair text copied without corruption");
            Check("nul_and_tail", buffer.NulAt(expected.Length) && buffer.TailUnchanged(expected.Length), "NUL immediately after response; all later wchar and prefix guards unchanged");

            RenderPanelService.EffectPath = null;
            RenderPanelService.Throw = true;
            buffer.Reset();
            bool escaped = false;
            int exceptionCode = -1;
            calls = RenderPanelService.Calls;
            try { exceptionCode = PanelDataTransport.Dispatch("{}", buffer.Output, PanelDataTransport.Capacity, reportDirectory); }
            catch { escaped = true; }
            Check("service_exception_contained", !escaped && exceptionCode == 0 && RenderPanelService.Calls == calls + 1 && buffer.FirstIsNul && buffer.TailUnchanged(0), "ordinary service exception converted to transport failure; no exception escapes");
            RenderPanelService.Throw = false;

            foreach (string response in new[] { null, new string('x', PanelDataTransport.Capacity), "{\"ok\":true}\0trailing" })
            {
                RenderPanelService.Response = response;
                buffer.Reset();
                calls = RenderPanelService.Calls;
                int code = PanelDataTransport.Dispatch("{}", buffer.Output, PanelDataTransport.Capacity, reportDirectory);
                Check("invalid_response_" + (response == null ? "null" : response.Length.ToString()), code == 0 && RenderPanelService.Calls == calls + 1 && buffer.FirstIsNul && buffer.TailUnchanged(0), "rejected without partial response or retry");
            }
            // Exact boundary: Capacity includes the one trailing UTF16 NUL.
            RenderPanelService.Response = "{\"value\":\"" + new string('x', PanelDataTransport.Capacity - 13) + "\"}";
            expected = RenderPanelService.Response;
            buffer.Reset();
            int boundaryCode = PanelDataTransport.Dispatch(new string('x', PanelDataTransport.MaxRequestChars), buffer.Output, PanelDataTransport.Capacity, reportDirectory);
            Check("response_capacity_boundary", expected.Length == PanelDataTransport.Capacity - 1 && boundaryCode == 1 && buffer.Read() == expected && buffer.NulAt(expected.Length) && buffer.TailUnchanged(expected.Length), "Capacity-1 response chars accepted with final NUL");
        }
        Check("file_action_not_repeated", File.ReadAllLines(effect).Length == 1, "capacity/refusal/exception/response failures never retried prior save");
    }
#else
    private static void RunService(string reportDirectory)
    {
        Report.Mode = "production_transport_with_production_file_service";
        using (var buffer = new Buffer())
        {
            foreach (string request in new[] { "{\"action\":\"未知动作 🎬\"}", "not json", "{\"action\":\"save_task\"}" })
            {
                buffer.Reset();
                bool escaped = false;
                int code = -1;
                try { code = PanelDataTransport.Dispatch(request, buffer.Output, PanelDataTransport.Capacity, reportDirectory); }
                catch { escaped = true; }
                string response = code == 1 ? buffer.Read() : string.Empty;
                bool jsonError = false;
                if (code == 1)
                {
                    using (var input = new MemoryStream(Encoding.UTF8.GetBytes(response)))
                        jsonError = !((BusinessResponse)new DataContractJsonSerializer(typeof(BusinessResponse)).ReadObject(input)).Ok;
                }
                Check("business_error_" + request, !escaped && code == 1 && jsonError && buffer.NulAt(response.Length) && buffer.TailUnchanged(response.Length), "complete bounded error JSON delivered; business failure is distinct from transport failure");
            }
            buffer.Reset();
            int invalidCapacity = PanelDataTransport.Dispatch("{\"action\":\"save_task\"}", buffer.Output, 0, reportDirectory);
            Check("real_service_capacity_probe_refused", invalidCapacity == 0 && buffer.AllUnchanged(), "no sizing probe executed");
        }
    }
#endif

    private static int Main(string[] args)
    {
        if (args.Length != 1) { Console.Error.WriteLine("Usage: harness <report-directory>"); return 2; }
        string directory = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(directory);
        try
        {
#if PANEL_TRANSPORT_PROBE
            RunProbe(directory);
#else
            RunService(directory);
#endif
            Report.NativeOrGameAssemblyLoaded = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name.StartsWith("TaleWorlds", StringComparison.OrdinalIgnoreCase)
                || a.GetName().Name.StartsWith("SandBox", StringComparison.OrdinalIgnoreCase));
            Check("no_game_assembly_loaded", !Report.NativeOrGameAssemblyLoaded, "only isolated test and .NET framework assemblies");
        }
        catch (Exception ex) { Check("unexpected_exception", false, ex.ToString()); }
        string reportPath = Path.Combine(directory, "panel-transport-" +
#if PANEL_TRANSPORT_PROBE
            "probe"
#else
            "service"
#endif
            + ".json");
        using (var stream = new FileStream(reportPath, FileMode.Create, FileAccess.Write, FileShare.Read))
            new DataContractJsonSerializer(typeof(Result)).WriteObject(stream, Report);
        Console.WriteLine("Checks: " + Report.Checks.Count(c => c.Passed) + "/" + Report.Checks.Count + "; " + reportPath);
        return Report.Checks.All(c => c.Passed) ? 0 : 1;
    }
}
