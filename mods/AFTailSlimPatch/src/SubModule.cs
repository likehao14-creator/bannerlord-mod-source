using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace AFTailSlimPatch
{
    public sealed class SubModule : MBSubModuleBase
    {
        private const string TailSlimOffFileName = "AFTailSlimPatch.off";
        private const string CacheKeepOffFileName = "AFCacheKeepPatch.off";

        private static readonly object LogGate = new object();
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private int _installAttempted;
        private bool _tailSlimDisabled;
        private bool _cacheKeepDisabled;
        private bool _bothDisabledByOff;
        private CacheKeepInstallStatus _cacheKeepStatus;
        private string _fatalError;

        private static string DllDir
        {
            get
            {
                return Path.GetDirectoryName(typeof(SubModule).Assembly.Location) ?? ".";
            }
        }

        private static string ModuleRoot
        {
            get
            {
                return Path.GetFullPath(Path.Combine(DllDir, "..", ".."));
            }
        }

        private static CacheKeepInstallStatus InstallConfiguredHooks(
            Assembly afAssembly,
            bool tailSlimDisabled,
            bool cacheKeepDisabled,
            Action<string> log,
            out Exception tailSlimError)
        {
            if (log == null)
            {
                throw new ArgumentNullException(nameof(log));
            }

            tailSlimError = null;
            if (tailSlimDisabled)
            {
                log("[TailSlim] disabled_by_off file=" + TailSlimOffFileName);
            }
            else
            {
                try
                {
                    PromptCacheHook.Install(afAssembly, log);
                }
                catch (Exception ex)
                {
                    tailSlimError = ex;
                    log("[TailSlim] FATAL_INSTALL_ERROR " + ex);
                }
            }

            if (cacheKeepDisabled)
            {
                log("[CacheKeep] disabled_by_off file=" + CacheKeepOffFileName);
                return CacheKeepInstallStatus.DisabledByOff;
            }

            try
            {
                return CacheKeepHook.Install(afAssembly, log);
            }
            catch (Exception ex)
            {
                log("[CacheKeep] [ERROR] Install: " + ex);
                return CacheKeepInstallStatus.SkippedContractMismatch;
            }
        }

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            string dllDir = DllDir;
            _tailSlimDisabled = File.Exists(Path.Combine(dllDir, TailSlimOffFileName));
            _cacheKeepDisabled = File.Exists(Path.Combine(dllDir, CacheKeepOffFileName));
            WriteLog(string.Format(
                "[AFTailSlimPatch] init tailSlim={0} cacheKeep={1}",
                _tailSlimDisabled ? "disabled_by_off" : "enabled",
                _cacheKeepDisabled ? "disabled_by_off" : "enabled"));

            if (_tailSlimDisabled && _cacheKeepDisabled)
            {
                _bothDisabledByOff = true;
                _cacheKeepStatus = CacheKeepInstallStatus.DisabledByOff;
                WriteLog("[TailSlim] disabled_by_off file=" + TailSlimOffFileName);
                WriteLog("[CacheKeep] disabled_by_off file=" + CacheKeepOffFileName);
                return;
            }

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

            _cacheKeepStatus = InstallConfiguredHooks(
                afAssembly,
                _tailSlimDisabled,
                _cacheKeepDisabled,
                WriteLog,
                out Exception tailSlimError);

            if (tailSlimError != null)
            {
                _fatalError = tailSlimError.Message;
                ExceptionDispatchInfo.Capture(tailSlimError).Throw();
            }
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            if (_fatalError != null)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "AFTailSlimPatch 安装失败：" + _fatalError,
                    Colors.Red));
                return;
            }

            if (_bothDisabledByOff)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "AF 对话缓存优化：尾包瘦身与缓存保活均已由 .off 文件关闭",
                    Colors.Yellow));
                return;
            }

            if (Volatile.Read(ref _installAttempted) == 0)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "AFTailSlimPatch 警告：主界面前尚未检测到 AnimusForge 程序集加载",
                    Colors.Yellow));
                WriteLog("WARN AnimusForge assembly not yet loaded at OnBeforeInitialModuleScreenSetAsRoot");
                return;
            }

            string tailStatus = _tailSlimDisabled ? "尾包瘦身:关(.off)" : "尾包瘦身:开";
            string keepStatus;
            Color color = Colors.Green;
            switch (_cacheKeepStatus)
            {
                case CacheKeepInstallStatus.DisabledByOff:
                    keepStatus = "缓存保活:关(.off)";
                    break;
                case CacheKeepInstallStatus.SkippedLegacyMounted:
                    keepStatus = "缓存保活:让位旧版";
                    color = Colors.Yellow;
                    break;
                case CacheKeepInstallStatus.SkippedContractMismatch:
                    keepStatus = "缓存保活:跳过(签名不匹配)";
                    color = Colors.Yellow;
                    break;
                default:
                    keepStatus = "缓存保活:开";
                    break;
            }

            InformationManager.DisplayMessage(new InformationMessage(
                string.Format("AF 对话缓存优化（{0} | {1}）", tailStatus, keepStatus),
                color));
        }

        protected override void OnSubModuleUnloaded()
        {
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoaded;
            PromptCacheHook.Uninstall();
            CacheKeepHook.Uninstall();
            base.OnSubModuleUnloaded();
        }

        private static void WriteLog(string message)
        {
            string logDir = Path.Combine(ModuleRoot, "Logs");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "TailSlim.log");
            string line = DateTime.UtcNow.ToString("O") + " " + message + Environment.NewLine;
            lock (LogGate)
            {
                if (File.Exists(logPath) && new FileInfo(logPath).Length > 5 * 1024 * 1024)
                {
                    File.Delete(logPath);
                }
                File.AppendAllText(logPath, line, Utf8NoBom);
            }
        }
    }
}
