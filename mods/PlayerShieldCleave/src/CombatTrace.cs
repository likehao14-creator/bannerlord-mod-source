using System;
using System.Collections.Concurrent;
using System.Threading;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace PlayerShieldCleave
{
    // Short field trace for the open first-contact regression. Buffer worker output for the main thread.
    internal static class CombatTrace
    {
        private const int Limit = 120;
        private static readonly ConcurrentQueue<string> Pending = new ConcurrentQueue<string>();
        private static int _sequence;

        internal struct HitEntry
        {
            internal int Sequence;
            internal CombatCollisionResult Collision;
            internal MeleeCollisionReaction Reaction;
            internal CrushThroughState Crush;
            internal float Momentum;
            internal int Attacker;
            internal int Target;
            internal string Relation;
        }

        internal static void HitPrefix(ref AttackCollisionData __0, Agent __1, Agent __2, float __4,
            MeleeCollisionReaction __5, CrushThroughState __6, out HitEntry __state)
        {
            __state = default;
            if (__0.StrikeType != (int)StrikeType.Swing || __0.IsAlternativeAttack || __0.IsHorseCharge) return;
            int sequence = Reserve(__1);
            if (sequence == 0) return;
            __state = new HitEntry
            {
                Sequence = sequence, Collision = __0.CollisionResult, Momentum = __4, Reaction = __5, Crush = __6,
                Attacker = __1.Index, Target = __2?.Index ?? -1, Relation = Relation(__1, __2)
            };
        }

        internal static void HitFinalizer(ref AttackCollisionData __0, float __4, MeleeCollisionReaction __5,
            bool __10, HitEntry __state, bool __runOriginal)
        {
            if (__state.Sequence == 0) return;
            Pending.Enqueue(FormattableString.Invariant(
                $"[PlayerShieldCleave] #{__state.Sequence} hit a={__state.Attacker} v={__state.Target} {__state.Relation} progress={__0.AttackProgress:F3} collision={__state.Collision}>{__0.CollisionResult} flags={__0.CollisionHitResultFlags} brush={__10} crush={__state.Crush} reaction={__state.Reaction}>{__5} momentum={__state.Momentum:F3}>{__4:F3} damage={__0.InflictedDamage} original={__runOriginal}"));
        }

        internal static void GuardFinalizer(Agent __0, Agent __1, CombatCollisionResult __2, bool __4, StrikeType __5,
            float __8, bool __14)
        {
            if (__5 != StrikeType.Swing || __4) return;
            int sequence = Reserve(__0);
            if (sequence == 0) return;
            Pending.Enqueue(FormattableString.Invariant(
                $"[PlayerShieldCleave] #{sequence} guard a={__0.Index} v={__1.Index} {Relation(__0, __1)} progress={__8:F3} collision={__2} crushed={__14}"));
        }

        internal static void Flush()
        {
            while (Pending.TryDequeue(out string line))
                Debug.Print(line);
        }

        private static int Reserve(Agent attacker)
        {
            if (attacker == null || attacker != Agent.Main || Volatile.Read(ref _sequence) >= Limit) return 0;
            int sequence = Interlocked.Increment(ref _sequence);
            return sequence <= Limit ? sequence : 0;
        }

        private static string Relation(Agent attacker, Agent target) =>
            target == null ? "world" : attacker.IsFriendOf(target) ? "ally" : attacker.IsEnemyOf(target) ? "enemy" : "neutral";
    }
}
