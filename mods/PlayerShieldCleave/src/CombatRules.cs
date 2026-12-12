using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace PlayerShieldCleave
{
    internal static class CombatRules
    {
        internal static bool AppliesTo(Agent agent, int scope)
        {
            if (agent.IsMainAgent && agent.IsMine) return true;
            if (scope == 0 || Campaign.Current == null) return false;

            var hero = (agent.Character as CharacterObject)?.HeroObject;
            return hero != null && hero.CompanionOf == null && hero.Clan == Clan.PlayerClan;
        }

        internal static bool Roll(float percent) =>
            percent >= 100f || (percent > 0f && MBRandom.RandomFloat * 100f < percent);
    }
}
