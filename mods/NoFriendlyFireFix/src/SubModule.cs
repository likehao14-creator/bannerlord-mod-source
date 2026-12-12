using System;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace NoFriendlyFireFix
{
    public sealed class NoFriendlyFireFixSubModule : MBSubModuleBase
    {
        private Harmony _harmony;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();

            try
            {
                _harmony = new Harmony("qikan.nofriendlyfirefix");
                _harmony.PatchAll();
                FileLog.Log("[NoFriendlyFireFix] patched RegisterBlow");
            }
            catch (Exception exception)
            {
                FileLog.Log("[NoFriendlyFireFix] Harmony patching failed: " + exception);
            }
        }

        protected override void OnSubModuleUnloaded()
        {
            if (_harmony != null)
            {
                try
                {
                    _harmony.UnpatchAll(_harmony.Id);
                }
                catch
                {
                }

                _harmony = null;
            }

            base.OnSubModuleUnloaded();
        }
    }
}
