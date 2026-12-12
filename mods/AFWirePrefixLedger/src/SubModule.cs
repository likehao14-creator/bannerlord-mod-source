using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace AFWirePrefixLedger
{
    public sealed class SubModule : MBSubModuleBase
    {
        private static readonly object LogGate = new object();
        private int _installAttempted;
        private string _fatalError;

        private static string ModuleRoot
        {
            get
            {
                string dllDir = Path.GetDirectoryName(typeof(SubModule).Assembly.Location);
                return Path.GetFullPath(Path.Combine(dllDir, "..", ".."));
            }
        }

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoaded;
            Assembly loadedAf = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "AnimusForge", StringComparison.Ordinal));
            if (loadedAf != null)
            {
                TryInstall(loadedAf);
            }
        }

        private void OnAssemblyLoaded(object sender, AssemblyLoadEventArgs args)
        {
            if (string.Equals(args.LoadedAssembly.GetName().Name, "AnimusForge", StringComparison.Ordinal))
            {
                TryInstall(args.LoadedAssembly);
            }
        }

        private void TryInstall(Assembly afAssembly)
        {
            if (Interlocked.Exchange(ref _installAttempted, 1) != 0)
            {
                return;
            }
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoaded;

            try
            {
                TransportLedgerHook.Install(afAssembly, WriteLog);
            }
            catch (Exception ex)
            {
                _fatalError = ex.Message;
                WriteLog("FATAL_INSTALL_ERROR " + ex);
                throw;
            }
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            if (_fatalError != null)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "AFWirePrefixLedger 安装失败：" + _fatalError,
                    Colors.Red));
                return;
            }

            if (Volatile.Read(ref _installAttempted) == 0)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "AFWirePrefixLedger 警告：主界面前尚未检测到 AnimusForge 程序集加载",
                    Colors.Yellow));
                WriteLog("WARN AnimusForge assembly not yet loaded at OnBeforeInitialModuleScreenSetAsRoot");
                return;
            }

            InformationManager.DisplayMessage(new InformationMessage(
                "AFWirePrefixLedger v0.1.1 已挂载",
                Colors.Green));
        }

        protected override void OnSubModuleUnloaded()
        {
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoaded;
            TransportLedgerHook.Uninstall();
            base.OnSubModuleUnloaded();
        }

        private static void WriteLog(string message)
        {
            string logDir = Path.Combine(ModuleRoot, "Logs");
            Directory.CreateDirectory(logDir);
            string line = DateTime.UtcNow.ToString("o") + " " + message + Environment.NewLine;
            lock (LogGate)
            {
                File.AppendAllText(Path.Combine(logDir, "WireLedger.log"), line);
            }
        }
    }
}
