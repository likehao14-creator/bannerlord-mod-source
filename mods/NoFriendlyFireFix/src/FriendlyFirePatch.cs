using System;
using HarmonyLib;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace NoFriendlyFireFix
{
    /// <summary>
    /// 把「同队之间的物理伤害」在最后一刻清零。
    ///
    /// 挂载点选择：Agent.RegisterBlow 是所有命中结算的唯一收口
    /// （内部会转调 HandleBlow），伤害模型那一层有多重覆盖、
    /// 谁最后注册谁生效，改模型容易被别的模组顶掉，这里谁都绕不过。
    ///
    /// 安全性依据（原版 HandleBlow 实证）：
    ///   b.DamagedPercentage = (float)b.InflictedDamage / HealthLimit;
    ///   ...
    ///   if (b.InflictedDamage &lt;= 0) return;
    /// ⇒ 把 InflictedDamage 清零后，原版在放完命中音效就 return，
    ///   后面的掉血、受伤状态、AI 反应、击杀判定全部不执行。
    /// </summary>
    [HarmonyPatch(typeof(Agent), "RegisterBlow")]
    internal static class RegisterBlowPatch
    {
        private static int _loggedOnce;

        private static bool Prefix(Agent __instance, ref Blow blow)
        {
            try
            {
                if (__instance == null || !__instance.IsHuman)
                {
                    return true;
                }

                // -1 = 无攻击者（跌落、脚本伤害等）
                if (blow.OwnerId < 0)
                {
                    return true;
                }

                // 伤害类型本就无效，交给原版
                if ((int)blow.DamageType == 0)
                {
                    return true;
                }

                // 已经是 0 伤害，没必要再处理
                if (blow.InflictedDamage <= 0 && blow.SelfInflictedDamage <= 0)
                {
                    return true;
                }

                Mission mission = Mission.Current;
                if (mission == null)
                {
                    return true;
                }

                Agent attacker = FindAgent(mission, blow.OwnerId);
                if (attacker == null || !attacker.IsHuman)
                {
                    return true;
                }

                // 自己打自己（跌落、反冲）不处理
                if (attacker == __instance)
                {
                    return true;
                }

                if (attacker.Team == null || __instance.Team == null)
                {
                    return true;
                }

                // 只有同一支队伍才清零；跨阵营照常
                if (attacker.Team != __instance.Team)
                {
                    return true;
                }

                blow.InflictedDamage = 0;
                blow.SelfInflictedDamage = 0;

                if (System.Threading.Interlocked.Exchange(ref _loggedOnce, 1) == 0)
                {
                    try
                    {
                        FileLog.Log("[NoFriendlyFireFix] first blocked blow: " + attacker.Name + " -> " + __instance.Name);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
                // 任何异常都不影响原流程
            }

            return true;
        }

        /// <summary>
        /// 按 agent index 取 Agent。
        /// 先走 O(1) 的列表下标（大多数情况命中），Index 对不上再退化成遍历。
        /// </summary>
        private static Agent FindAgent(Mission mission, int index)
        {
            MBReadOnlyList<Agent> agents = mission.Agents;
            if (agents == null)
            {
                return null;
            }

            int count = agents.Count;

            // 快速路径：骑砍里 Agents 的下标通常等于 Agent.Index
            if (index < count)
            {
                Agent direct = agents[index];
                if (direct != null && direct.Index == index)
                {
                    return direct;
                }
            }

            // 回退：Index 与下标不一致时（有 agent 被移除过）逐个找
            for (int i = 0; i < count; i++)
            {
                Agent agent = agents[i];
                if (agent != null && agent.Index == index)
                {
                    return agent;
                }
            }

            return null;
        }
    }
}
