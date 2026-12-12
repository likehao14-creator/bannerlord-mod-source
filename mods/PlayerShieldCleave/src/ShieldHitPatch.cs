using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace PlayerShieldCleave
{
    internal static class ShieldHitPatch
    {
        // GetDefendCollisionResults can run on the engine's collision workers.
        private static readonly ThreadLocal<Random> DefendRandom =
            new ThreadLocal<Random>(() => new Random(Guid.NewGuid().GetHashCode()));

        private struct SwingContinuation
        {
            internal float Momentum;
            internal MeleeCollisionReaction Reaction;
        }

        private static readonly AccessTools.StructFieldRef<AttackCollisionData, bool> FrontShield =
            AccessTools.StructFieldRefAccess<AttackCollisionData, bool>("_attackBlockedWithShield");
        private static readonly AccessTools.StructFieldRef<AttackCollisionData, bool> CorrectSide =
            AccessTools.StructFieldRefAccess<AttackCollisionData, bool>("_correctSideShieldBlock");
        private static readonly AccessTools.StructFieldRef<AttackCollisionData, bool> BackShield =
            AccessTools.StructFieldRefAccess<AttackCollisionData, bool>("_collidedWithShieldOnBack");
        private static readonly AccessTools.StructFieldRef<AttackCollisionData, int> Result =
            AccessTools.StructFieldRefAccess<AttackCollisionData, int>("_collisionResult");
        private static readonly AccessTools.StructFieldRef<AttackCollisionData, BoneBodyPartType> BodyPart =
            AccessTools.StructFieldRefAccess<AttackCollisionData, BoneBodyPartType>("<VictimHitBodyPart>k__BackingField");

        internal static readonly MethodInfo PrefixMethod = AccessTools.DeclaredMethod(typeof(ShieldHitPatch), nameof(Prefix));

        internal static readonly MethodInfo PostfixMethod = AccessTools.DeclaredMethod(typeof(ShieldHitPatch), nameof(Postfix));

        internal static readonly MethodInfo DefendPostfixMethod =
            AccessTools.DeclaredMethod(typeof(ShieldHitPatch), nameof(DefendPostfix));

        internal static MethodInfo DefendTarget() => AccessTools.DeclaredMethod(typeof(Mission),
            "GetDefendCollisionResults", new[]
            {
                typeof(Agent), typeof(Agent), typeof(CombatCollisionResult), typeof(int), typeof(bool),
                typeof(StrikeType), typeof(Agent.UsageDirection), typeof(float), typeof(float), typeof(bool),
                typeof(bool), typeof(bool), typeof(float).MakeByRefType(), typeof(float).MakeByRefType(),
                typeof(bool).MakeByRefType()
            });

        internal static MethodInfo Target() => AccessTools.DeclaredMethod(typeof(Mission), "MeleeHitCallback", new[]
        {
            typeof(AttackCollisionData).MakeByRefType(), typeof(Agent), typeof(Agent), typeof(GameEntity),
            typeof(float).MakeByRefType(), typeof(MeleeCollisionReaction).MakeByRefType(), typeof(CrushThroughState),
            typeof(Vec3), typeof(Vec3), typeof(HitParticleResultData).MakeByRefType(), typeof(bool)
        });

        private static void DefendPostfix(Agent __0, Agent __1, CombatCollisionResult __2, int __3,
            bool __4, StrikeType __5, bool __10, ref float __12, ref float __13, ref bool __14)
        {
            if (__4 || __10 || __5 != StrikeType.Swing || __3 < 0 || !IsActiveGuard(__2) ||
                GameNetwork.IsSessionActive || __1.CurrentMortalityState == Agent.MortalityState.Invulnerable)
                return;

            var settings = CleaveSettings.Instance;
            bool guardScope = settings.GuardBreakEnabled && CombatRules.AppliesTo(__0, settings.GuardBreakScope.SelectedIndex);
            bool allyScope = settings.CleaveEnabled && settings.PassThroughAllies &&
                CombatRules.AppliesTo(__0, settings.CleaveScope.SelectedIndex);
            if (!guardScope && !allyScope) return;

            bool enemy = __0.IsEnemyOf(__1);
            float chance;
            if (enemy)
            {
                if (!guardScope) return;
                chance = settings.GuardBreakChance;
            }
            else
            {
                if (!allyScope || !__0.IsFriendOf(__1)) return;
                chance = settings.CleaveChance;
            }

            var weapon = __0.Equipment[__3];
            if (weapon.IsEmpty || !weapon.CurrentUsageItem.IsMeleeWeapon) return;

            if (chance >= 100f || (chance > 0f && DefendRandom.Value.NextDouble() * 100d < chance))
            {
                // Native keeps sweeping when crush-through wins the active guard check.
                __14 = true;
                __12 = 0f;
                __13 = 0f;
            }
        }

        private static void Prefix(ref AttackCollisionData __0, Agent __1, Agent __2, float __4,
            ref MeleeCollisionReaction __5, ref CrushThroughState __6, bool __10, out SwingContinuation __state)
        {
            __state = default;
            if (__5 == MeleeCollisionReaction.ContinueChecking || __4 <= 0f || !IsWeaponSwing(in __0) ||
                __1 == null || __2 == null || GameNetwork.IsSessionActive ||
                !__2.IsActive() || __2.CurrentMortalityState == Agent.MortalityState.Invulnerable ||
                __0.AffectorWeaponSlotOrMissileIndex < 0)
                return;

            var settings = CleaveSettings.Instance;
            bool canBreakGuard = settings.GuardBreakEnabled && CombatRules.AppliesTo(__1, settings.GuardBreakScope.SelectedIndex);
            bool canCleave = settings.CleaveEnabled && CombatRules.AppliesTo(__1, settings.CleaveScope.SelectedIndex);
            if (!canBreakGuard && !canCleave) return;

            var weapon = __1.Equipment[__0.AffectorWeaponSlotOrMissileIndex];
            if (weapon.IsEmpty || !weapon.CurrentUsageItem.IsMeleeWeapon ||
                MissionCombatMechanicsHelper.HitWithAnotherBone(in __0, __1, in weapon))
                return;

            var collision = __0.CollisionResult;
            bool guarded = __0.AttackBlockedWithShield || __0.CollidedWithShieldOnBack || IsActiveGuard(collision);
            bool enemy = __1.IsEnemyOf(__2);
            if (!enemy)
            {
                bool passedGuard = __6 == CrushThroughState.CrushedThisFrame;
                if (canCleave && settings.PassThroughAllies && __1.IsFriendOf(__2) &&
                    (passedGuard || ((guarded || collision == CombatCollisionResult.StrikeAgent) &&
                        CombatRules.Roll(settings.CleaveChance))))
                    ContinueWithoutDamage(ref __0, __4, ref __5, out __state);
                return;
            }

            if (__10)
            {
                if (canCleave && __6 == CrushThroughState.CrushedThisFrame && CombatRules.Roll(settings.CleaveChance))
                    ContinueWithoutDamage(ref __0, __4, ref __5, out __state);
                return;
            }

            if (!guarded && collision != CombatCollisionResult.StrikeAgent) return;

            if (guarded)
            {
                // Active guards already received their chance in GetDefendCollisionResults.
                if (!__0.CollidedWithShieldOnBack || !canBreakGuard || !CombatRules.Roll(settings.GuardBreakChance))
                    return;
                NormalizeGuardContact(ref __0, __2);
                __6 = CrushThroughState.None;
            }

            if (canCleave && CombatRules.Roll(settings.CleaveChance))
            {
                // Native still remembers the penetration. Do not charge its momentum penalty to this body hit.
                if (__6 == CrushThroughState.CrushedThisFrame)
                    __6 = CrushThroughState.None;
                __state = new SwingContinuation { Momentum = __4, Reaction = MeleeCollisionReaction.SlicedThrough };
            }
        }

        private static bool IsActiveGuard(CombatCollisionResult collision) =>
            collision == CombatCollisionResult.Blocked || collision == CombatCollisionResult.Parried ||
            collision == CombatCollisionResult.ChamberBlocked;

        private static void ContinueWithoutDamage(ref AttackCollisionData hit, float momentum,
            ref MeleeCollisionReaction reaction, out SwingContinuation state)
        {
            hit.AttackerStunPeriod = 0f;
            hit.DefenderStunPeriod = 0f;
            reaction = MeleeCollisionReaction.ContinueChecking;
            state = new SwingContinuation { Momentum = momentum, Reaction = reaction };
        }

        private static void Postfix(ref float __4, ref MeleeCollisionReaction __5, SwingContinuation __state, bool __runOriginal)
        {
            if (!__runOriginal || __state.Momentum <= 0f) return;

            __4 = __state.Momentum;
            __5 = __state.Reaction;
        }

        private static bool IsWeaponSwing(in AttackCollisionData hit) =>
            hit.IsColliderAgent && !hit.IsMissile && !hit.IsAlternativeAttack && !hit.IsHorseCharge &&
            hit.StrikeType == (int)StrikeType.Swing;

        private static void NormalizeGuardContact(ref AttackCollisionData hit, Agent victim)
        {
            // A guard contact can lack a body location; use the torso so armor still applies.
            if (hit.CollisionBoneIndex < 0 || hit.VictimHitBodyPart == BoneBodyPartType.None)
            {
                hit.SetCollisionBoneIndexForAreaDamage(victim.Monster.SpineUpperBoneIndex);
                BodyPart(ref hit) = BoneBodyPartType.Chest;
            }

            FrontShield(ref hit) = false;
            CorrectSide(ref hit) = false;
            BackShield(ref hit) = false;
            Result(ref hit) = (int)CombatCollisionResult.StrikeAgent;
            hit.AttackerStunPeriod = 0f;
            hit.DefenderStunPeriod = 0f;
            hit.IsShieldBroken = false;
        }
    }
}
