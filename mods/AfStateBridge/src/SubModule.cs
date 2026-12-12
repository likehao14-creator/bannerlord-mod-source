using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace AfStateBridge
{
    /// <summary>
    /// AfStateBridge（AF 状态桥接）v1.0.1
    ///
    /// 目的：让 AnimusForge 在对话时"知道"家族存续 / 部队重建 / 军团调度这三层状态，
    /// 从而让 NPC 的对白能自然反映这些变化。
    ///
    /// 背景：ClanContinuity 与 PartyRebuild **都没有 AF 桥**（DLL 里 AnimusForge 出现 0 次），
    /// 所以他们的效果 AF 完全看不见；MartialStratagem 自带桥但只覆盖军令信使。
    /// 本补丁补上这个缺口。
    ///
    /// 铁律：只读状态、只追加文本；任何一步失败都只记日志，不抛、不崩、不影响对话。
    /// </summary>
    public class SubModule : MBSubModuleBase
    {
        internal const string Version = "1.0.1";
        private static Harmony _harmony;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            try
            {
                Harmony.DEBUG = false;
                BridgeLog.Write("=== AfStateBridge v" + Version + " OnSubModuleLoad ===");
            }
            catch { }
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);
            try
            {
                if (_harmony == null) _harmony = new Harmony("dev.likehao.af_state_bridge");
                AfPromptPatch.TryPatch(_harmony);
            }
            catch (Exception e)
            {
                BridgeLog.Write("OnGameStart 挂载失败: " + e.Message);
            }
        }
    }
}
