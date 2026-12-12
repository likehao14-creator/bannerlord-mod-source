using System.Diagnostics;
using AnimusForge;
using HarmonyLib;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace AFSceneListen
{
    public sealed class SubModule : MBSubModuleBase
    {
        private const string PatchId = "AFSceneListen.SceneAudience";
        private const string SupportedBuild = "1.9.5.0";
        private bool _installed;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            var version = FileVersionInfo.GetVersionInfo(typeof(ShoutBehavior).Assembly.Location).FileVersion;
            if (version != SupportedBuild)
                return;
            var harmony = new Harmony(PatchId);
            try
            {
                SceneListenPatches.Install(harmony);
                _installed = true;
            }
            finally
            {
                if (!_installed)
                    harmony.UnpatchAll(PatchId);
            }
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            if (!_installed)
                InformationManager.DisplayMessage(new InformationMessage(new TextObject(
                    "{=AFSceneListen_Incompatible}Scene Listening requires AnimusForge 1.9.5; no patches were installed.").ToString()));
        }

        protected override void OnSubModuleUnloaded()
        {
            if (_installed)
            {
                ThoughtPatches.Clear();
                new Harmony(PatchId).UnpatchAll(PatchId);
            }
            base.OnSubModuleUnloaded();
        }
    }
}
