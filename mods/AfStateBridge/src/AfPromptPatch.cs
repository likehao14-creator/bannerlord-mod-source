using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;

namespace AfStateBridge
{
    /// <summary>
    /// AF 注入补丁：把家族/部队/军团状态塞进 AF 的 NPC 上下文。
    ///
    /// 挂载点（按稳健度排序，能挂上哪个用哪个）：
    ///   ① AnimusForge.VanillaIssueOfferBridge.BuildRuntimePromptBlockForExternal —— 通用运行时提示注入，首选
    ///   ② PersonaIdentityPromptCaptureAdapter.BuildNpcClanRoleHintForPrompt    —— 家族角色提示，次选
    ///
    /// 纪律：每个目标独立 try/catch；找不到就记日志跳过，绝不让整个补丁失败。
    /// </summary>
    internal static class AfPromptPatch
    {
        private static bool _hook1;
        private static bool _hook2;

        internal static void TryPatch(Harmony harmony)
        {
            Assembly af = FindAssembly("AnimusForge");
            if (af == null)
            {
                BridgeLog.Write("[AF] 未找到 AnimusForge 程序集，状态桥接未启用");
                return;
            }

            TryHook(harmony, af.GetType("AnimusForge.VanillaIssueOfferBridge", true),
                "BuildRuntimePromptBlockForExternal", ref _hook1, "RuntimePromptBlock");
            TryHook(harmony, af.GetType("AnimusForge.Refactor.Adapters.PersonaIdentityPromptCaptureAdapter", true),
                "BuildNpcClanRoleHintForPrompt", ref _hook2, "NpcClanRoleHint");

            if (!_hook1 && !_hook2)
                BridgeLog.Write("[AF] 两个注入点都没挂上，状态桥接未启用（AF 版本可能已重构）");
            else
                BridgeLog.Write("[AF] 状态桥接挂载完成（RuntimePromptBlock=" + _hook1 + " ClanRoleHint=" + _hook2 + "）");
        }

        private static void TryHook(Harmony harmony, Type target, string method, ref bool flag, string tag)
        {
            if (flag) return;

            try
            {
                const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                MethodInfo m = target.GetMethod(method, flags, null, new[] { typeof(Hero) }, null);
                if (m == null || m.ReturnType != typeof(string))
                {
                    BridgeLog.Write("[AF] 未找到 " + method + "（跳过）");
                    return;
                }
                harmony.Patch(m, null,
                    new HarmonyMethod(typeof(AfPromptPatch).GetMethod("Postfix", BindingFlags.Static | BindingFlags.Public)));
                flag = true;
                BridgeLog.Write("[AF] 已挂载 " + tag + " ← " + target.Name + "." + method);
            }
            catch (Exception e)
            {
                BridgeLog.Write("[AF] 挂载 " + method + " 失败: " + e.Message);
            }
        }

        /// <summary>
        /// 统一 postfix：给 __result 追加状态块。签名宽松，AF 侧不同重载都能对上。
        /// </summary>
        public static void Postfix(Hero __0, ref string __result)
        {
            try
            {
                string block = StateSnapshot.Build(__0);
                if (string.IsNullOrEmpty(block)) return;

                if (string.IsNullOrEmpty(__result)) __result = block;
                else if (!__result.Contains("【当前家族与军事状态】"))
                    __result = __result + "\n" + block;
            }
            catch (Exception e)
            {
                BridgeLog.Write("[AF] Postfix EX: " + e.Message);
            }
        }

        private static Assembly FindAssembly(string simpleName)
        {
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { if (a.GetName().Name == simpleName) return a; } catch { }
                }
            }
            catch { }
            return null;
        }
    }
}
