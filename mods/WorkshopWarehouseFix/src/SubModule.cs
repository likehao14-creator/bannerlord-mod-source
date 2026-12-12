using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace WorkshopWarehouseFix
{
    public class SubModule : MBSubModuleBase
    {
        private const string HarmonyId = "WorkshopWarehouseFix.BloodlustWorkshopCap";

        private static bool _loggedOnce;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            try
            {
                new Harmony(HarmonyId).PatchAll(typeof(SubModule).Assembly);
                Log("OK 补丁已挂载：工坊上限抬升 + 仓库名册空值兜底");
            }
            catch (Exception ex)
            {
                Log("FAILED 补丁挂载失败：" + ex.GetType().Name + " - " + ex.Message);
            }
        }

        internal static void Log(string message)
        {
            try
            {
                string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (string.IsNullOrEmpty(dir))
                {
                    return;
                }
                File.AppendAllText(Path.Combine(dir, "WorkshopWarehouseFix.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
            }
            catch
            {
            }
        }

        internal static void LogOnce(string message)
        {
            if (_loggedOnce)
            {
                return;
            }
            _loggedOnce = true;
            Log(message);
        }

        /// <summary>
        /// 反射拿到原版的私有方法 GetWarehouseRoster(Settlement)。
        /// 拿不到就返回 null，调用方一律「放行」，绝不改变原行为。
        /// </summary>
        internal static readonly MethodInfo GetRosterMethod =
            AccessTools.Method(typeof(WorkshopsCampaignBehavior), "GetWarehouseRoster",
                new[] { typeof(Settlement) });

        /// <summary>该工坊所在的定居点有没有仓库名册。判断不了时返回 true（放行）。</summary>
        internal static bool HasWarehouseRoster(Workshop workshop)
        {
            try
            {
                if (workshop == null || workshop.Settlement == null)
                {
                    return false;
                }
                if (GetRosterMethod == null)
                {
                    return true;
                }
                Campaign campaign = Campaign.Current;
                if (campaign == null || campaign.CampaignBehaviorManager == null)
                {
                    return true;
                }
                WorkshopsCampaignBehavior behavior =
                    campaign.CampaignBehaviorManager.GetBehavior<WorkshopsCampaignBehavior>();
                if (behavior == null)
                {
                    return true;
                }
                return GetRosterMethod.Invoke(behavior, new object[] { workshop.Settlement }) != null;
            }
            catch
            {
                return true;
            }
        }
    }

    /// <summary>
    /// ① 治本：把 MaximumWorkshopsPlayerCanHave 抬到「当前生效工坊模型」的实际上限。
    ///
    /// 只补 DefaultWorkshopModel（原版默认实现）。嗜血那类模组的 MaximumWorkshopsPlayerCanHave
    /// 是直接转发给它的上一个模型（即 DefaultWorkshopModel），所以补在这里对整条链都生效。
    /// 原版场景下 need == __result，不会做任何改动。
    /// </summary>
    [HarmonyPatch(typeof(DefaultWorkshopModel), nameof(DefaultWorkshopModel.MaximumWorkshopsPlayerCanHave), MethodType.Getter)]
    internal static class WorkshopCapPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ref int __result)
        {
            try
            {
                Campaign campaign = Campaign.Current;
                if (campaign == null || campaign.Models == null)
                {
                    return;
                }
                var model = campaign.Models.WorkshopModel;
                if (model == null)
                {
                    return;
                }
                int maxTier = campaign.Models.ClanTierModel.MaxClanTier;
                int need = model.GetMaxWorkshopCountForClanTier(maxTier);
                SubModule.LogOnce(string.Format(
                    "数值：原版 MaximumWorkshopsPlayerCanHave={0}，当前模型 GetMaxWorkshopCountForClanTier(MaxClanTier={1})={2} → {3}",
                    __result, maxTier, need, need > __result ? "已抬升" : "无需改动"));
                if (need > __result)
                {
                    __result = need;
                }
            }
            catch
            {
            }
        }
    }

    /// <summary>② 兜底：返回 ExplainedNumber 的两个方法。</summary>
    [HarmonyPatch]
    internal static class RosterGuardExplained
    {
        private const string Prefix_ = "TaleWorlds.CampaignSystem.CampaignBehaviors.IWorkshopWarehouseCampaignBehavior.";

        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string name in new[] { "GetInputDailyChange", "GetOutputDailyChange" })
            {
                MethodInfo m = AccessTools.Method(typeof(WorkshopsCampaignBehavior), Prefix_ + name);
                if (m != null)
                {
                    SubModule.Log("兜底已挂：" + name);
                    yield return m;
                }
                else
                {
                    SubModule.Log("兜底未找到目标：" + name);
                }
            }
        }

        [HarmonyPrefix]
        private static bool Prefix(Workshop __0, ref ExplainedNumber __result)
        {
            if (SubModule.HasWarehouseRoster(__0))
            {
                return true;
            }
            __result = new ExplainedNumber(0f);
            return false;
        }
    }

    /// <summary>② 兜底：返回 int 的两个方法。</summary>
    [HarmonyPatch]
    internal static class RosterGuardInt
    {
        private const string Prefix_ = "TaleWorlds.CampaignSystem.CampaignBehaviors.IWorkshopWarehouseCampaignBehavior.";

        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string name in new[] { "GetInputCount", "GetOutputCount" })
            {
                MethodInfo m = AccessTools.Method(typeof(WorkshopsCampaignBehavior), Prefix_ + name);
                if (m != null)
                {
                    SubModule.Log("兜底已挂：" + name);
                    yield return m;
                }
                else
                {
                    SubModule.Log("兜底未找到目标：" + name);
                }
            }
        }

        [HarmonyPrefix]
        private static bool Prefix(Workshop __0, ref int __result)
        {
            if (SubModule.HasWarehouseRoster(__0))
            {
                return true;
            }
            __result = 0;
            return false;
        }
    }
}
