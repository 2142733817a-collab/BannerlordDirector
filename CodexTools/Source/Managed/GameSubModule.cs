using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    public sealed class SubModule : MBSubModuleBase
    {
        internal const string Version = "0.8.11";
        private static readonly object LogLock = new object();
        internal static bool IsClientHost { get; private set; }

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            string hostDirectory = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
            IsClientHost = IntPtr.Size == 8 && string.Equals(new DirectoryInfo(hostDirectory).Name,
                "Win64_Shipping_Client", StringComparison.OrdinalIgnoreCase);
            Log("v" + Version + " pure_game_director; client_host=" + IsClientHost);
            if (IsClientHost) { try { GameDirectorFramework.Install(this); } catch (Exception ex) { Log("Framework initialization failed: " + ex); } }
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            if (!IsClientHost) return;
            try { GameDirectorFramework.InitializeServices(this); }
            catch (Exception ex) { Log("Framework services failed: " + ex); }
            try { GameDirectorEntry.InitializeMainMenu(); }
            catch (Exception ex) { Log("Main menu registration failed: " + ex); }
        }

        protected override void OnSubModuleUnloaded()
        {
            try { GameDirectorScreen.CloseActive(); GameDirectorFramework.Uninstall(); }
            finally { base.OnSubModuleUnloaded(); }
        }

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            if (IsClientHost) { GameDirectorScreen.Tick(); GameDirectorEntry.ProcessPendingRestart(); }
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            base.OnMissionBehaviorInitialize(mission);
            if (!IsClientHost || mission == null || GameNetwork.IsMultiplayer) return;
            try { GameDirectorFramework.InitializeServices(this); }
            catch (Exception ex) { Log("Mission framework services failed: " + ex); }
            try
            {
                if (mission.GetMissionBehavior<GameDirectorMissionLogic>() == null)
                    mission.AddMissionBehavior(new GameDirectorMissionLogic());
            }
            catch (Exception ex) { Log("Mission entry registration failed: " + ex); }
        }

        internal static void Log(string message)
        {
            if (GameDirectorFramework.TryLog(message)) return;
            try
            {
                string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mount and Blade II Bannerlord", "Logs");
                lock (LogLock)
                {
                    Directory.CreateDirectory(directory);
                    File.AppendAllText(Path.Combine(directory, "BannerlordAnimationRender.log"),
                        DateTimeOffset.Now.ToString("O") + " " + message + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch { /* Diagnostics must not interrupt a game callback. */ }
        }
    }

    public sealed class GameDirectorMissionLogic : MissionLogic
    {
        private bool _ended;
        private DateTime _nextFailureLog;
        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            if (_ended) return;
            GameDirectorRuntime runtime = GameDirectorRuntime.TryGet(Mission);
            if (runtime == null) return;
            try { runtime.Tick(dt); }
            catch (Exception ex)
            {
                // A failed optional panel must not write one log entry per frame.
                if (DateTime.UtcNow >= _nextFailureLog)
                {
                    _nextFailureLog = DateTime.UtcNow.AddSeconds(5);
                    SubModule.Log("Director tick failed: " + ex);
                }
            }
        }

        public override void OnEndMissionInternal()
        {
            _ended = true;
            try { GameDirectorRuntime.TryGet(Mission)?.DisposeSession(); }
            catch (Exception ex) { SubModule.Log("Director cleanup failed: " + ex); }
            base.OnEndMissionInternal();
        }
    }
}
