using System;
using System.Threading;
using System.Windows.Forms;

namespace BannerlordAnimationRender
{
    internal static class RenderPanelHost
    {
        private static readonly object Gate = new object();
        private static bool _accepting;
        private static long _generation;
        private static Thread _thread;
        private static RenderPanelForm _form;
        private static bool _closing;
        private static bool _reopenRequested;

        internal static void Enable()
        {
            lock (Gate) { _accepting = true; ++_generation; }
        }

        internal static bool Open(string gameRoot, string runtimeSummary, Action<string> log)
        {
            lock (Gate)
            {
                if (!_accepting) return false;
                if (_thread != null)
                {
                    RenderPanelForm existing = _form;
                    long requestGeneration = _generation;
                    if (_closing || existing == null || existing.IsDisposed || existing.Disposing)
                    {
                        // Coalesced while starting; retained while closing so a
                        // rapid close -> menu click is not silently discarded.
                        _reopenRequested = true;
                    }
                    else if (existing.IsHandleCreated)
                    {
                        try
                        {
                            existing.BeginInvoke((Action)(() =>
                            {
                                lock (Gate)
                                {
                                    if (!_accepting || requestGeneration != _generation || _closing
                                        || !ReferenceEquals(_form, existing) || existing.IsDisposed) return;
                                    if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
                                    existing.Activate();
                                }
                            }));
                        }
                        catch (InvalidOperationException) { _reopenRequested = true; }
                    }
                    return true;
                }
                long generation = _generation;
                _thread = new Thread(() => Run(generation, gameRoot, runtimeSummary, log)) { Name = "Bannerlord Animation Render Panel", IsBackground = true };
                _thread.SetApartmentState(ApartmentState.STA);
                try { _thread.Start(); }
                catch { _thread = null; throw; }
                return true;
            }
        }

        private static void Run(long generation, string gameRoot, string summary, Action<string> log)
        {
            bool repeat;
            do
            {
                repeat = false;
                try
                {
                    using (var form = new RenderPanelForm(gameRoot, summary, log))
                    {
                        // Create our HWND without showing it, so Stop can post
                        // Close even before this thread enters Application.Run.
                        IntPtr handle = form.Handle;
                        lock (Gate)
                        {
                            if (!_accepting || generation != _generation) return;
                            _form = form;
                            _closing = false;
                            _reopenRequested = false;
                        }
                        form.FormClosing += delegate
                        {
                            lock (Gate) { if (ReferenceEquals(_form, form)) _closing = true; }
                        };
                        Application.Run(form);
                    }
                }
                catch (Exception ex) { log("Render panel failed: " + ex.GetType().Name + ": " + ex.Message); }
                finally
                {
                    lock (Gate)
                    {
                        if (ReferenceEquals(_thread, Thread.CurrentThread))
                        {
                            _form = null;
                            repeat = _accepting && generation == _generation && _reopenRequested;
                            _reopenRequested = false;
                            _closing = false;
                            if (!repeat) _thread = null;
                        }
                    }
                }
            }
            while (repeat);
        }

        internal static void Stop()
        {
            lock (Gate)
            {
                _accepting = false;
                ++_generation;
                _reopenRequested = false;
                RenderPanelForm form = _form;
                if (form != null && form.IsHandleCreated && !form.IsDisposed)
                {
                    try { form.BeginInvoke((Action)(() => { if (!form.IsDisposed) form.Close(); })); }
                    catch (InvalidOperationException) { }
                }
            }
        }
    }
}
