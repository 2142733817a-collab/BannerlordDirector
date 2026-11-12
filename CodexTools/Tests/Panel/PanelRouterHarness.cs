using System;
using System.Runtime.InteropServices;
namespace BannerlordAnimationRender
{
    // Independent inert services count dispatch, never load the engine.
    public static class EditorDirectorService
    {
        public static int Calls;
        public static string Handle(string request) { Calls++; return "{\"ok\":true,\"schema_version\":2}"; }
    }
    public static class RenderPanelService
    {
        public static int Calls;
        public static string Handle(string request, string root) { Calls++; return "{\"ok\":true,\"legacy\":true}"; }
    }
    public static class PanelRouterHarness
    {
        public static int Main()
        {
            try
            {
                int passed = 0;
                Action<bool, string> check = (ok, name) => {
                    if (!ok) throw new Exception(name);
                    passed++; Console.WriteLine("PASS: " + name);
                };
                var memory = Marshal.AllocHGlobal(PanelDataTransport.Capacity * 2);
                try
                {
                    Func<string, string> router = value => PanelServiceRouter.Handle(value, "unused");
                    int code = PanelDataTransport.Dispatch("{\"schema_version\":2,\"action\":\"director_add_mesh\"}", memory, PanelDataTransport.Capacity, router);
                    check(code == 1 && EditorDirectorService.Calls == 1 && RenderPanelService.Calls == 0, "protocol 2 dispatches director once");
                    check(Marshal.PtrToStringUni(memory).Contains("schema_version"), "UTF16 director acknowledgement delivered");
                    foreach (string request in new[] { "{\"schema_version\":1}", "{\"schema_version\":0}", "{}" })
                        PanelDataTransport.Dispatch(request, memory, PanelDataTransport.Capacity, router);
                    check(RenderPanelService.Calls == 3 && EditorDirectorService.Calls == 1, "existing file protocol preserves legacy service routing");
                    foreach (string request in new[] { "{\"schema_version\":3}", "[]", "null", "not json", "{\"schema_version\":\"bad\"}" })
                    {
                        PanelDataTransport.Dispatch(request, memory, PanelDataTransport.Capacity, router);
                        check(Marshal.PtrToStringUni(memory).Contains("false"), "invalid envelope produces business error: " + request);
                    }
                    check(RenderPanelService.Calls == 3 && EditorDirectorService.Calls == 1, "invalid envelope invokes neither service");
                    check(PanelDataTransport.Dispatch("{\"schema_version\":2}", memory, 1, router) == 0 && EditorDirectorService.Calls == 1, "bad buffer refuses before director mutation");
                    check(PanelDataTransport.Dispatch("{}", memory, PanelDataTransport.Capacity, (Func<string,string>)null) == 0, "missing router fails without callback");
                    check(PanelDataTransport.Dispatch("{}", memory, PanelDataTransport.Capacity, value => { throw new Exception("test"); }) == 0, "dispatcher exception remains inside managed boundary");
                }
                finally { Marshal.FreeHGlobal(memory); }
                Console.WriteLine("Panel router checks: " + passed + "; engine not loaded.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
