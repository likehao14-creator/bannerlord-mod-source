using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;

namespace AfStateBridge
{
    /// <summary>
    /// 家族 / 部队 / 军团状态快照器。
    ///
    /// 只做一件事：给定一个 Hero（AF 正在对话的 NPC），把它当前所处的
    /// 「家族存续 → 部队状态 → 军团调度」三层的**可叙述事实**拼成一小段中文文本，
    /// 交给 AF 塞进对话上下文。
    ///
    /// 设计纪律（吸取 AF 1.5 重构教训）：
    ///   ① 全程反射访问 ClanContinuity / PartyRebuild / MartialStratagem 的类型；
    ///      找不到就返回 null，**绝不抛异常、绝不阻塞对话**。
    ///   ② 只读公开的原版属性（Clan/Kingdom/Party/Army），三方模组的私有状态读不到就跳过，
    ///      不写任何猜测性内容。
    ///   ③ 输出**短**（≤ 约 400 字），只写"当前状态"，不写历史——历史交给 AF 记忆。
    /// </summary>
    internal static class StateSnapshot
    {
        // ---- 缓存反射结果，避免每次对话都重新查找 ----
        private static Type _tClanContinuity;
        private static Type _tPartyRebuild;
        private static Type _tMartialStratagem;
        private static bool _probed;

        private static void Probe()
        {
            if (_probed) return;
            _probed = true;
            _tClanContinuity = FindType("ClanContinuity.SubModule")
                           ?? FindType("ClanContinuity.ClanContinuityBehavior");
            _tPartyRebuild = FindType("PartyRebuild.SubModule")
                          ?? FindType("PartyRebuild.PartyRebuildBehavior");
            _tMartialStratagem = FindType("MartialStratagem.SubModule")
                              ?? FindType("MartialStratagem.MartialStratagemBehavior");
            BridgeLog.Write("[Probe] ClanContinuity=" + (_tClanContinuity != null)
                          + " PartyRebuild=" + (_tPartyRebuild != null)
                          + " MartialStratagem=" + (_tMartialStratagem != null));
        }

        private static Type FindType(string name)
        {
            try { return Type.GetType(name + ", " + name.Split('.')[0], false); }
            catch { return null; }
        }

        /// <summary>
        /// 主入口：为某个 NPC 生成状态块。返回 null 表示无内容可注入。
        /// </summary>
        internal static string Build(Hero npc)
        {
            if (npc == null) return null;
            Probe();

            var parts = new List<string>();
            try { AppendClan(parts, npc); } catch (Exception e) { BridgeLog.Write("AppendClan EX: " + e.Message); }
            try { AppendParty(parts, npc); } catch (Exception e) { BridgeLog.Write("AppendParty EX: " + e.Message); }
            try { AppendArmy(parts, npc); } catch (Exception e) { BridgeLog.Write("AppendArmy EX: " + e.Message); }

            if (parts.Count == 0) return null;
            return "【当前家族与军事状态】" + string.Join("；", parts.ToArray()) + "。";
        }

        // ---------------- 一、家族层 ----------------

        private static void AppendClan(List<string> parts, Hero npc)
        {
            Clan clan = npc.Clan;
            if (clan == null)
            {
                // 无家族 = ClanContinuity 明确保护/处置的状态
                parts.Add("此人此刻无所属家族（我朝已止无国家族的到期消散之例，尚可存续）");
                return;
            }

            string clanName = SafeName(clan.Name);
            string role = npc.IsClanLeader ? "族长" : "";
            Kingdom kingdom = clan.Kingdom;
            string kingdomName = kingdom != null ? SafeName(kingdom.Name) : null;

            var sb = new StringBuilder();
            sb.Append("此人是").Append(clanName).Append("家族的一员");
            if (!string.IsNullOrEmpty(role)) sb.Append("，居族长之位");
            if (kingdomName != null)
                sb.Append("，家族隶属于").Append(kingdomName);
            else
                sb.Append("，其家族如今不属任何王国（旧国已亡，家族尚存）");
            parts.Add(sb.ToString());

            // 家族规模（若可读）
            try
            {
                int nobles = clan.Heroes != null ? clan.Heroes.Count : -1;
                if (nobles >= 0) parts.Add("家族现有成员约 " + nobles + " 人");
            }
            catch { }
        }

        // ---------------- 二、部队层 ----------------

        private static void AppendParty(List<string> parts, Hero npc)
        {
            MobileParty party = npc.PartyBelongedTo;
            if (party == null)
            {
                // 没带兵：可能是被俘、未到任、或(PartyRebuild 场景)刚战败待重建
                if (npc.IsPrisoner)
                    parts.Add("此人眼下身陷囹圄，无兵在侧");
                else
                    parts.Add("此人眼下未领一兵（或因战败失队、或尚未到任）");
                return;
            }

            var sb = new StringBuilder();
            sb.Append("统率「").Append(SafeName(party.Name)).Append("」");
            try
            {
                int men = party.MemberRoster != null ? party.MemberRoster.TotalManCount : -1;
                if (men >= 0) sb.Append("，麾下约 ").Append(men).Append(" 人");
            }
            catch { }

            try
            {
                if (party.Ships != null && party.Ships.Count > 0)
                    sb.Append("，并配有战船 ").Append(party.Ships.Count).Append(" 艘");
            }
            catch { }

            parts.Add(sb.ToString());
        }

        // ---------------- 三、军团层 ----------------

        private static void AppendArmy(List<string> parts, Hero npc)
        {
            Army army = null;
            try { army = npc.PartyBelongedTo != null ? npc.PartyBelongedTo.Army : null; } catch { }

            if (army == null)
            {
                try
                {
                    if (npc.Clan != null && npc.Clan.Kingdom != null)
                    {
                        Kingdom k = npc.Clan.Kingdom;
                        if (k.Leader == Hero.MainHero && k.RulingClan == Hero.MainHero.Clan)
                            parts.Add("本国行元帅制，军团由帅帐编组调度");
                    }
                }
                catch { }
                return;
            }

            try
            {
                string leader = army.LeaderParty != null && army.LeaderParty.LeaderHero != null
                    ? SafeName(army.LeaderParty.LeaderHero.Name) : "某位领主";
                int count = army.Parties != null ? army.Parties.Count : -1;
                var sb = new StringBuilder();
                sb.Append("此人现隶于").Append(leader).Append("麾下的军团");
                if (count > 0) sb.Append("，该军团共 ").Append(count).Append(" 支部队");
                parts.Add(sb.ToString());
            }
            catch { }
        }

        // ---------------- 工具 ----------------

        private static string SafeName(object textObject)
        {
            try
            {
                if (textObject == null) return "（未名）";
                string s = textObject.ToString();
                return string.IsNullOrWhiteSpace(s) ? "（未名）" : s;
            }
            catch { return "（未名）"; }
        }
    }
}
