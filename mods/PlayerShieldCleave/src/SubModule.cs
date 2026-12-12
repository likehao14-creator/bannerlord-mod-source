using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace PlayerShieldCleave
{
    public sealed class SubModule : MBSubModuleBase
    {
        private readonly Harmony _harmony = new Harmony("local.playershieldcleave");
        private MethodInfo _target;
        private MethodInfo _defendTarget;
        private MethodInfo _shrugTarget;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            Attach();
        }

        public override void OnSubModuleActivated()
        {
            base.OnSubModuleActivated();
            Attach();
        }

        public override void OnSubModuleDeactivated()
        {
            Detach();
            base.OnSubModuleDeactivated();
        }

        protected override void OnApplicationTick(float dt)
        {
            CombatTrace.Flush();
        }

        protected override void OnSubModuleUnloaded()
        {
            CombatTrace.Flush();
            Detach();
            base.OnSubModuleUnloaded();
        }

        private void Attach()
        {
            if (_target != null) return;

            MethodInfo target = ShieldHitPatch.Target()
                ?? throw new MissingMethodException(typeof(Mission).FullName, "MeleeHitCallback");
            MethodInfo defendTarget = ShieldHitPatch.DefendTarget()
                ?? throw new MissingMethodException(typeof(Mission).FullName, "GetDefendCollisionResults");
            MethodInfo shrugTarget = AccessTools.DeclaredMethod(typeof(MissionCombatMechanicsHelper),
                nameof(MissionCombatMechanicsHelper.DecideAgentShrugOffBlow), new[]
                {
                    typeof(Agent), typeof(AttackCollisionData).MakeByRefType(), typeof(Blow).MakeByRefType()
                }) ?? throw new MissingMethodException(typeof(MissionCombatMechanicsHelper).FullName,
                    nameof(MissionCombatMechanicsHelper.DecideAgentShrugOffBlow));
            _harmony.Patch(target,
                prefix: new HarmonyMethod(ShieldHitPatch.PrefixMethod) { priority = Priority.First },
                postfix: new HarmonyMethod(ShieldHitPatch.PostfixMethod) { priority = Priority.Last });
            _harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(CombatTrace), nameof(CombatTrace.HitPrefix)) { priority = int.MaxValue },
                finalizer: new HarmonyMethod(typeof(CombatTrace), nameof(CombatTrace.HitFinalizer)) { priority = int.MinValue });
            _target = target;
            _harmony.Patch(defendTarget,
                postfix: new HarmonyMethod(ShieldHitPatch.DefendPostfixMethod) { priority = Priority.Last },
                finalizer: new HarmonyMethod(typeof(CombatTrace), nameof(CombatTrace.GuardFinalizer)) { priority = int.MinValue });
            _defendTarget = defendTarget;
            _harmony.Patch(shrugTarget, postfix: new HarmonyMethod(NoStaggerPatch.PostfixMethod) { priority = int.MinValue });
            _shrugTarget = shrugTarget;
        }

        private void Detach()
        {
            if (_target == null) return;

            _harmony.Unpatch(_target, ShieldHitPatch.PrefixMethod);
            _harmony.Unpatch(_target, ShieldHitPatch.PostfixMethod);
            _harmony.Unpatch(_target, AccessTools.DeclaredMethod(typeof(CombatTrace), nameof(CombatTrace.HitPrefix)));
            _harmony.Unpatch(_target, AccessTools.DeclaredMethod(typeof(CombatTrace), nameof(CombatTrace.HitFinalizer)));
            _harmony.Unpatch(_defendTarget, ShieldHitPatch.DefendPostfixMethod);
            _harmony.Unpatch(_defendTarget, AccessTools.DeclaredMethod(typeof(CombatTrace), nameof(CombatTrace.GuardFinalizer)));
            _harmony.Unpatch(_shrugTarget, NoStaggerPatch.PostfixMethod);
            _target = null;
            _defendTarget = null;
            _shrugTarget = null;
        }
    }
}
