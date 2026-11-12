using System;
using System.Runtime.InteropServices;

namespace BannerlordAnimationRender
{
    // Single fixed-size exchange. Never call Handle for a capacity probe: a
    // request can create a task file and must not be replayed to size a reply.
    internal static class PanelDataTransport
    {
        internal const int Capacity = 262144;
        internal const int MaxRequestChars = 65536;

        internal static int Dispatch(string request, IntPtr output, int capacity, string gameRoot)
        {
            return Dispatch(request, output, capacity, value => RenderPanelService.Handle(value, gameRoot));
        }

        internal static int Dispatch(string request, IntPtr output, int capacity, Func<string, string> handle)
        {
            if (output == IntPtr.Zero || capacity != Capacity) return 0;
            try
            {
                Marshal.WriteInt16(output, 0);
                if (request == null || request.Length == 0 || request.Length > MaxRequestChars) return 0;
                if (handle == null) return 0;
                string response = handle(request);
                if (response == null || response.Length >= Capacity || response.IndexOf('\0') >= 0) return 0;
                char[] text = response.ToCharArray();
                Marshal.Copy(text, 0, output, text.Length);
                Marshal.WriteInt16(output, text.Length * 2, 0);
                return 1;
            }
            catch
            {
                // No managed exception may escape a reverse P/Invoke into Qt.
                return 0;
            }
        }
    }
}
