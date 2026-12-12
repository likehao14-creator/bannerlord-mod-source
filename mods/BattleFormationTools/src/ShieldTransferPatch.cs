using System;
using HarmonyLib;
using TaleWorlds.MountAndBlade.ViewModelCollection.Order;

namespace BattleFormationTools
{
    internal static class ShieldTransferPatch
    {
        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(MissionOrderTroopControllerVM), nameof(MissionOrderTroopControllerVM.ExecuteConfirmTransfer)),
                prefix: new HarmonyMethod(typeof(ShieldTransferPatch), nameof(ConfirmPrefix)));
            harmony.Patch(AccessTools.Method(typeof(MissionOrderTroopControllerVM), nameof(MissionOrderTroopControllerVM.ExecuteSelectTransferTroop)),
                postfix: new HarmonyMethod(typeof(ShieldTransferPatch), nameof(TargetSelected)));
            harmony.Patch(AccessTools.Method(typeof(MissionOrderTroopControllerVM), nameof(MissionOrderTroopControllerVM.ExecuteReset)),
                postfix: new HarmonyMethod(typeof(ShieldTransferPatch), nameof(Reset)));
        }

        private static bool ConfirmPrefix(MissionOrderTroopControllerVM __instance, Action ___OnTransferFinished)
        {
            if (!ShieldTransferMixin.Instances.TryGetValue(__instance, out var mixin) || !mixin.IsFiltering) return true;
            mixin.Confirm(___OnTransferFinished);
            return false;
        }

        private static void TargetSelected(MissionOrderTroopControllerVM __instance)
        {
            if (ShieldTransferMixin.Instances.TryGetValue(__instance, out var mixin)) mixin.RefreshTarget();
        }

        private static void Reset(MissionOrderTroopControllerVM __instance)
        {
            if (ShieldTransferMixin.Instances.TryGetValue(__instance, out var mixin)) mixin.ResetFilter();
        }
    }
}
