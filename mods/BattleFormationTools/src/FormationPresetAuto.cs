using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace BattleFormationTools
{
    internal sealed class FormationPresetAuto : MissionLogic
    {
        [Flags]
        private enum Trigger { MountChanged = 1, Ammunition = 2 }

        private static readonly Func<Agent, int> SamePriority = _ => 1;
        private static TransferNative transferNative;
        private readonly FormationPresetAutoOptions options;
        private readonly Dictionary<Agent, Trigger> pending = new Dictionary<Agent, Trigger>();
        private readonly HashSet<Agent> manual = new HashSet<Agent>();

        private delegate void TransferNative(Formation source, Formation target, int count, Func<Agent, int> priority,
            bool excludeBannerman, List<Agent> excluded);

        private FormationPresetAuto(FormationPresetAutoOptions options) => this.options = options;

        internal static void Install(Harmony harmony)
        {
            transferNative = AccessTools.MethodDelegate<TransferNative>(AccessTools.DeclaredMethod(typeof(Formation),
                "TransferUnitsWithPriorityFunction", new[] { typeof(Formation), typeof(int), typeof(Func<Agent, int>), typeof(bool), typeof(List<Agent>) }));
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(FormationPresetAuto), name);

            harmony.Patch(AccessTools.DeclaredMethod(typeof(OrderController), nameof(OrderController.SetOrderWithFormationAndNumber),
                    new[] { typeof(OrderType), typeof(Formation), typeof(int) }),
                prefix: Hook(nameof(TrackCountTransfer)), postfix: Hook(nameof(ProtectTransferred)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(OrderController), nameof(OrderController.TransferUnitWithPriorityFunction)),
                prefix: Hook(nameof(TrackExactTransfer)), postfix: Hook(nameof(ProtectTransferred)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Agent), "OnWeaponAmmoConsume", new[] { typeof(EquipmentIndex), typeof(short) }),
                postfix: Hook(nameof(ObserveAmmoConsumption)));
        }

        internal static void AddToMission(Mission mission)
        {
            if (Campaign.Current == null || GameNetwork.IsMultiplayerOrReplay) return;
            var options = FormationPresetAutoOptions.Read();
            if (options != null) mission.AddMissionBehavior(new FormationPresetAuto(options));
        }

        private bool Active => Mission.Mode == MissionMode.Battle && Mission.IsFieldBattle &&
            !Mission.IsMissionEnding && Mission.PlayerTeam?.IsPlayerGeneral == true;

        private sealed class ManualTransfer
        {
            internal readonly FormationPresetAuto Behavior;
            internal readonly Formation Target;
            internal readonly List<Agent> Before = new List<Agent>();

            internal ManualTransfer(FormationPresetAuto behavior, Formation target)
            {
                Behavior = behavior;
                Target = target;
            }
        }

        private static void TrackCountTransfer(OrderController __instance, OrderType __0, Formation __1,
            out ManualTransfer __state) =>
            __state = __0 == OrderType.Transfer ? SnapshotManualTransfer(__instance, __1) : null;

        private static void TrackExactTransfer(OrderController __instance, Formation __0, out ManualTransfer __state) =>
            __state = SnapshotManualTransfer(__instance, __0);

        private static ManualTransfer SnapshotManualTransfer(OrderController controller, Formation target)
        {
            var behavior = target.Team.Mission.GetMissionBehavior<FormationPresetAuto>();
            if (behavior == null || !behavior.Active || controller != behavior.Mission.PlayerTeam.PlayerOrderController) return null;
            var state = new ManualTransfer(behavior, target);
            foreach (var source in controller.SelectedFormations)
                if (source != target) source.ApplyActionOnEachUnit(state.Before.Add);
            return state;
        }

        private static void ProtectTransferred(ManualTransfer __state)
        {
            if (__state == null) return;
            foreach (var agent in __state.Before)
            {
                if (agent.Formation != __state.Target) continue;
                __state.Behavior.Protect(agent);
            }
        }

        internal static void ProtectDeploymentTransfer(Mission mission, IEnumerable<Agent> moved)
        {
            var behavior = mission.GetMissionBehavior<FormationPresetAuto>();
            if (behavior == null) return;
            foreach (var agent in moved) behavior.Protect(agent);
        }

        private void Protect(Agent agent)
        {
            manual.Add(agent);
            pending.Remove(agent);
        }

        private static void ObserveAmmoConsumption(Agent __instance, short __1)
        {
            if (__1 != 0) return;
            var behavior = __instance.Mission.GetMissionBehavior<FormationPresetAuto>();
            if (behavior != null && behavior.options.OutOfAmmoSlot >= 0)
                behavior.Queue(__instance, Trigger.Ammunition);
        }

        public override void OnAgentMount(Agent agent)
        {
            if (options.MountedSlot >= 0 || options.DismountedSlot >= 0)
                Queue(agent, Trigger.MountChanged);
        }

        public override void OnAgentDismount(Agent agent) => OnAgentMount(agent);

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            pending.Remove(affectedAgent);
            manual.Remove(affectedAgent);
        }

        private void Queue(Agent agent, Trigger trigger)
        {
            if (!Active || agent.Team != Mission.PlayerTeam || agent.Formation == null || manual.Contains(agent)) return;
            pending.TryGetValue(agent, out var previous);
            pending[agent] = previous | trigger;
        }

        public override void OnMissionTick(float dt)
        {
            if (pending.Count == 0) return;
            if (!Active)
            {
                pending.Clear();
                return;
            }

            var batch = pending.ToArray();
            pending.Clear();
            var controller = Mission.PlayerTeam.PlayerOrderController;
            var groups = new Dictionary<(Formation source, Formation target), HashSet<Agent>>();
            var bannerModel = MissionGameModels.Current.BattleBannerBearersModel;
            foreach (var entry in batch)
            {
                var agent = entry.Key;
                var source = agent.Formation;
                if (source == null || (uint)source.Index >= 8 || source.PlayerOwner != controller.Owner ||
                    source.IsAIControlled || !agent.IsHuman || !agent.IsActive() || agent.Health <= 0 ||
                    !agent.IsAIControlled || agent.IsPlayerControlled || agent.IsMainAgent || agent.IsHero ||
                    agent == source.Captain || agent.Banner != null || manual.Contains(agent) ||
                    !agent.CanBeAssignedForScriptedMovement() || HasStrategicPosts(source) ||
                    agent.Origin?.BattleCombatant != PartyBase.MainParty || bannerModel.GetFormationBannerBearers(source).Contains(agent) ||
                    FormationPresetStore.Get(agent.Character.StringId) == null) continue;

                int slot = Destination(agent, entry.Value);
                if (slot < 0 || slot == source.Index) continue;
                var target = Mission.PlayerTeam.GetFormation((FormationClass)slot);
                if (target.PlayerOwner != controller.Owner || (target.CountOfUnits > 0 && target.IsAIControlled) ||
                    HasStrategicPosts(target) ||
                    !OrdersAllowRidingState(target.CountOfUnits == 0 ? source.RidingOrder : target.RidingOrder, agent.HasMount)) continue;

                var pair = (source, target);
                if (!groups.TryGetValue(pair, out var selected))
                    groups.Add(pair, selected = new HashSet<Agent>());
                selected.Add(agent);
            }
            if (groups.Count == 0) return;

            bool hasRts = FormationRts.IsActive(Mission);
            foreach (var entry in groups)
            {
                var (source, target) = entry.Key;
                // Another group in this batch can have populated the destination and set its riding order.
                var order = target.CountOfUnits == 0 ? source.RidingOrder : target.RidingOrder;
                var selected = entry.Value;
                selected.RemoveWhere(agent => agent.Formation != source || agent.IsDetachedFromFormation ||
                    manual.Contains(agent) || !OrdersAllowRidingState(order, agent.HasMount));
                if (selected.Count == 0) continue;
                var excluded = new List<Agent>();
                source.ApplyActionOnEachUnit(agent => { if (!selected.Contains(agent)) excluded.Add(agent); });
                if (hasRts && target.CountOfUnits == 0) FormationRts.PrepareEmptyTarget(target);
                source.OnMassUnitTransferStart();
                target.OnMassUnitTransferStart();
                try
                {
                    transferNative(source, target, selected.Count, SamePriority, true, excluded);
                }
                finally
                {
                    source.OnMassUnitTransferEnd();
                    target.OnMassUnitTransferEnd();
                }

                if (hasRts)
                {
                    var moved = selected.Where(agent => agent.Formation == target).ToArray();
                    if (moved.Length != 0) FormationRts.ApplyTargetModes(target, moved);
                }
                // Native transfer already issues formation/unit lifecycle notifications. The player
                // order event would cancel RTS target selection and close the native order menu.
            }
        }

        private int Destination(Agent agent, Trigger trigger)
        {
            if ((trigger & Trigger.Ammunition) != 0 && options.OutOfAmmoSlot >= 0 && IsOutOfMissileAmmo(agent.Equipment))
                return options.OutOfAmmoSlot;
            if ((trigger & Trigger.MountChanged) == 0) return -1;
            return agent.HasMount ? options.MountedSlot : options.DismountedSlot;
        }

        private static bool HasStrategicPosts(Formation formation) =>
            formation.Detachments.Any(detachment => detachment is StrategicArea);

        private static bool OrdersAllowRidingState(RidingOrder order, bool mounted) => mounted
            ? order.OrderEnum != RidingOrder.RidingOrderEnum.Dismount
            : order.OrderEnum != RidingOrder.RidingOrderEnum.Mount;

        private static bool IsOutOfMissileAmmo(MissionEquipment equipment)
        {
            bool hasMissileWeapon = false;
            for (var slot = EquipmentIndex.WeaponItemBeginSlot; slot < EquipmentIndex.NumAllWeaponSlots; slot++)
            {
                var weapon = equipment[slot];
                if (weapon.IsEmpty) continue;
                var usage = weapon.GetRangedUsageIndex();
                if (usage < 0) continue;
                var kind = weapon.GetWeaponComponentDataForUsage(usage).WeaponClass;
                if (kind != WeaponClass.Bow && kind != WeaponClass.Crossbow && kind != WeaponClass.Sling) continue;
                hasMissileWeapon = true;
                if (equipment.HasAmmo(slot, out _, out _, out _)) return false;
            }
            return hasMissileWeapon;
        }
    }
}
