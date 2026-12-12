using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace QuickSiege
{
    public class SubModule : MBSubModuleBase
    {
        private const string HarmonyId = "QuickSiege.PlayerOnlySiegeSpeed";

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            try
            {
                new Harmony(HarmonyId).PatchAll(typeof(SubModule).Assembly);
                Log("OK: patch applied to DefaultSiegeEventModel.GetConstructionProgressPerHour");
            }
            catch (Exception ex)
            {
                Log("FAILED: " + ex.GetType().Name + " - " + ex.Message);
            }
        }

        internal static void Log(string message)
        {
            try
            {
                string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (string.IsNullOrEmpty(dir)) return;
                File.WriteAllText(Path.Combine(dir, "QuickSiege.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
            }
            catch
            {
            }
        }
    }

    // Vanilla builds engines at:  1 / (man_day_cost / manDayPower * 24)  progress per hour.
    // Multiplying the player's progress by man_day_cost is mathematically identical to
    // setting man_day_cost = 1, but it only touches sides the player is part of,
    // so AI-vs-AI sieges keep vanilla pacing.
    [HarmonyPatch(typeof(DefaultSiegeEventModel), "GetConstructionProgressPerHour")]
    internal static class SiegeSpeedPatch
    {
        [HarmonyPostfix]
        private static void Postfix(SiegeEngineType __0, ISiegeEventSide __2, ref float __result)
        {
            if (__0 == null || __result <= 0f)
            {
                return;
            }

            int manDayCost = __0.ManDayCost;
            if (manDayCost <= 1)
            {
                return;
            }

            if (!IsPlayerInvolved(__2))
            {
                return;
            }

            __result *= manDayCost;
        }

        private static bool IsPlayerInvolved(ISiegeEventSide side)
        {
            if (side == null)
            {
                return false;
            }

            try
            {
                PartyBase mainParty = PartyBase.MainParty;
                if (mainParty == null)
                {
                    return false;
                }

                return side.HasInvolvedPartyForEventType(mainParty);
            }
            catch
            {
                return false;
            }
        }
    }
}
