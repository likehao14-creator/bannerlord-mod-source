using System.Reflection;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace PlayerShieldCleave
{
    internal static class NoStaggerPatch
    {
        internal static readonly MethodInfo PostfixMethod = AccessTools.DeclaredMethod(typeof(NoStaggerPatch), nameof(Postfix));

        private static void Postfix(Agent __0, in AttackCollisionData __1, in Blow __2, ref bool __result)
        {
            if (__result || GameNetwork.IsSessionActive || __1.IsFallDamage || __1.IsHorseCharge ||
                __1.IsAlternativeAttack || __0.Health - __2.InflictedDamage < 1f)
                return;

            var settings = CleaveSettings.Instance;
            if (settings.NoStaggerEnabled && CombatRules.AppliesTo(__0, settings.NoStaggerScope.SelectedIndex) &&
                CombatRules.Roll(settings.NoStaggerChance))
                __result = true;
        }
    }
}
