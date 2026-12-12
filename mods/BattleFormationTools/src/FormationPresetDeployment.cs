using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Card = (TaleWorlds.Core.DeploymentFormationClass Class, int Primary, int Secondary);
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Missions.Handlers;
using TaleWorlds.MountAndBlade.ViewModelCollection.OrderOfBattle;

namespace BattleFormationTools
{
    internal static class FormationPresetDeployment
    {
        private static readonly ConditionalWeakTable<Mission, object> Applied = new ConditionalWeakTable<Mission, object>();

        private static readonly ConditionalWeakTable<Mission, TemporaryCards> ManualChanges = new ConditionalWeakTable<Mission, TemporaryCards>();
        private static readonly AccessTools.FieldRef<OrderOfBattleVM, bool> Initialized =
            AccessTools.FieldRefAccess<OrderOfBattleVM, bool>("_isInitialized");
        private static readonly AccessTools.FieldRef<OrderOfBattleVM, List<FormationClass>> AvailableTroopTypes =
            AccessTools.FieldRefAccess<OrderOfBattleVM, List<FormationClass>>("_availableTroopTypes");
        private static Action<OrderOfBattleVM> refreshWeights;
        private static Action<OrderOfBattleVM> refreshTroopLookup;
        private static Action<OrderOfBattleVM> refreshMissingFormations;

        private sealed class TemporaryCards
        {
            private readonly Card[] saved, applied;
            internal TemporaryCards(Card[] saved, Card[] applied) { this.saved = saved; this.applied = applied; }

            internal Card[] Restore(Card[] current)
            {
                var edited = new HashSet<FormationClass>();
                for (int i = 0; i < current.Length; i++)
                {
                    if (current[i] == applied[i]) continue;
                    var classes = current[i].Class.GetFormationClasses();
                    if (current[i].Class != applied[i].Class)
                    {
                        edited.UnionWith(classes);
                        edited.UnionWith(applied[i].Class.GetFormationClasses());
                    }
                    else
                    {
                        if (classes.Count > 0 && current[i].Primary != applied[i].Primary) edited.Add(classes[0]);
                        if (classes.Count > 1 && current[i].Secondary != applied[i].Secondary) edited.Add(classes[1]);
                    }
                }
                // A class change moves a whole card between slider groups. Preserve both groups together.
                int size;
                do
                {
                    size = edited.Count;
                    for (int i = 0; i < current.Length; i++)
                    {
                        if (saved[i].Class == applied[i].Class) continue;
                        var linked = saved[i].Class.GetFormationClasses();
                        linked.AddRange(applied[i].Class.GetFormationClasses());
                        if (edited.Overlaps(linked)) edited.UnionWith(linked);
                    }
                } while (edited.Count != size);

                var result = (Card[])saved.Clone();
                for (int i = 0; i < result.Length; i++)
                {
                    var classes = current[i].Class.GetFormationClasses();
                    if (current[i].Class != applied[i].Class ||
                        (saved[i].Class != applied[i].Class &&
                        (edited.Overlaps(classes) || edited.Overlaps(saved[i].Class.GetFormationClasses()))))
                        result[i] = current[i];
                    else if (current[i].Class == saved[i].Class)
                    {
                        // Native slider weights sum to 100 across all cards of the same troop class.
                        if (classes.Count > 0 && edited.Contains(classes[0])) result[i].Primary = current[i].Primary;
                        if (classes.Count > 1 && edited.Contains(classes[1])) result[i].Secondary = current[i].Secondary;
                    }
                }
                return result;
            }
        }

        private static Card ReadCard(OrderOfBattleFormationItemVM card)
        {
            var type = card.GetOrderOfBattleClass();
            // SPOrderOfBattleVM.SaveConfiguration writes zero weights for an unset class.
            return type == DeploymentFormationClass.Unset ? (type, 0, 0) : (type, card.Classes[0].Weight, card.Classes[1].Weight);
        }

        internal static bool Supports(Mission mission) => mission != null && Campaign.Current != null &&
            !GameNetwork.IsMultiplayerOrReplay && !mission.IsMissionEnding && mission.Mode == MissionMode.Deployment &&
            mission.IsFieldBattle && mission.PlayerTeam?.IsPlayerGeneral == true && mission.HasMissionBehavior<BattleDeploymentHandler>();

        internal static OrderOfBattleFormationItemVM[] Cards(OrderOfBattleVM vm) =>
            vm.FormationsFirstHalf.Concat(vm.FormationsSecondHalf).OrderBy(card => card.Formation.Index).ToArray();

        internal static bool CanUseSlot(Mission mission, Formation formation) => formation.Team == mission.PlayerTeam &&
            (uint)formation.Index < 8 && formation.PlayerOwner == mission.PlayerTeam.PlayerOrderController.Owner &&
            !formation.Detachments.Any(detachment => detachment is StrategicArea);

        internal static bool IsTransferable(Mission mission, Agent agent, Formation source, ICollection<Agent> bearers) =>
            agent.Formation == source && agent.IsHuman && agent.Health > 0 && !agent.IsPlayerControlled && !agent.IsHero &&
            !agent.IsMainAgent && agent != mission.InitialPlayerAgent && agent != source.Captain && agent.Banner == null &&
            !bearers.Contains(agent) && agent.CanBeAssignedForScriptedMovement() &&
            agent.Origin?.BattleCombatant == PartyBase.MainParty;

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(FormationPresetDeployment), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(OrderOfBattleVM), "DistributeAllTroops"),
                postfix: Hook(nameof(ApplyAfterDistribution)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(OrderOfBattleCampaignBehavior), nameof(OrderOfBattleCampaignBehavior.SetFormationInfos)),
                prefix: Hook(nameof(KeepManualTransferTemporary)));
            refreshWeights = Native("RefreshWeights");
            refreshTroopLookup = Native("UpdateTroopTypeLookUpTable");
            refreshMissingFormations = Native("RefreshMissingFormations");

            Action<OrderOfBattleVM> Native(string name) => AccessTools.MethodDelegate<Action<OrderOfBattleVM>>(
                AccessTools.DeclaredMethod(typeof(OrderOfBattleVM), name));
        }

        // Campaign's native save reads the same class/weight cards the player just previewed.
        // Preserve the earlier composition while retaining the hero and filter settings it writes.
        private static void KeepManualTransferTemporary(List<OrderOfBattleCampaignBehavior.OrderOfBattleFormationData> __0,
            bool __1)
        {
            var mission = Mission.Current;
            if (__1 || mission == null || !ManualChanges.TryGetValue(mission, out var changes)) return;
            var restored = changes.Restore(__0.Select(data => (data.FormationClass, data.PrimaryClassWeight, data.SecondaryClassWeight)).ToArray());
            for (int slot = 0; slot < restored.Length; slot++)
            {
                var native = __0[slot];
                var current = (native.FormationClass, native.PrimaryClassWeight, native.SecondaryClassWeight);
                var configuration = restored[slot];
                if (configuration == current) continue;
                __0[slot] = new OrderOfBattleCampaignBehavior.OrderOfBattleFormationData(native.Captain, native.HeroTroops,
                    configuration.Class, configuration.Primary, configuration.Secondary, native.Filters);
            }
        }

        internal static bool TransferInThisBattle(OrderOfBattleVM vm, Mission mission, OrderOfBattleFormationItemVM[] cards,
            Agent[] selected, Formation source, Formation target)
        {
            var destinations = selected.ToDictionary(agent => agent, _ => target);
            var touched = new HashSet<Formation> { source, target };
            if (!ApplyMoves(vm, mission, cards, destinations, touched, AvailableTroopTypes(vm), temporary: true)) return false;
            FormationPresetAuto.ProtectDeploymentTransfer(mission, selected);
            return true;
        }

        private static void ApplyAfterDistribution(OrderOfBattleVM __instance, Mission ____mission,
            bool ____isInitialized, List<FormationClass> ____availableTroopTypes)
        {
            // 1.4.8 Initialize calls DistributeAllTroops after loading the native configuration
            // and before setting _isInitialized and calculating card weights.
            var mission = ____mission;
            if (____isInitialized || Campaign.Current == null || GameNetwork.IsMultiplayerOrReplay ||
                mission.Mode != MissionMode.Deployment || !mission.IsFieldBattle ||
                !mission.PlayerTeam.IsPlayerGeneral || !mission.HasMissionBehavior<BattleDeploymentHandler>() ||
                Applied.TryGetValue(mission, out _)) return;
            Applied.Add(mission, new object());

            var team = mission.PlayerTeam;
            var cards = Cards(__instance);
            var formations = cards.Select(card => card.Formation).ToArray();
            var canUse = formations.Select(formation => CanUseSlot(mission, formation)).ToArray();
            var storedRules = FormationPresetStore.GetAll();
            var rules = storedRules.Where(pair =>
                pair.Value.Quotas.All(quota => canUse[quota.Key]) &&
                (!(pair.Value.RemainderSlot is int remainder) || canUse[remainder]))
                .ToDictionary(pair => pair.Key, pair => pair.Value);
            var recipes = FormationPresetStore.GetRecipes().Where(pair => canUse[pair.Key])
                .ToDictionary(pair => pair.Key, pair => pair.Value);
            if (rules.Count == 0 && recipes.Count == 0) return;
            var bannerModel = MissionGameModels.Current.BattleBannerBearersModel;
            var bearers = new HashSet<Agent>(formations.SelectMany(formation => bannerModel.GetFormationBannerBearers(formation)));
            var ordinals = new Dictionary<string, int>();
            var destinations = new Dictionary<Agent, Formation>();
            var touched = new HashSet<Formation>();
            var candidates = new List<(Agent, int, FormationEquipmentRole, int)>();

            void Assign(Agent agent, int slot)
            {
                var source = agent.Formation;
                if (source.Index == slot) return;
                var target = formations[slot];
                destinations.Add(agent, target);
                touched.Add(source);
                touched.Add(target);
            }

            foreach (var agent in team.ActiveAgents.OrderBy(agent => agent.Index))
            {
                var source = agent.Formation;
                if (source == null || (uint)source.Index >= formations.Length || !canUse[source.Index] ||
                    !IsTransferable(mission, agent, source, bearers)) continue;

                var troopId = agent.Character.StringId;
                int slot = -1;
                if (rules.TryGetValue(troopId, out var rule))
                {
                    ordinals.TryGetValue(troopId, out var ordinal);
                    ordinals[troopId] = ordinal + 1;
                    slot = rule.TargetForOrdinal(ordinal);
                }
                if (slot >= 0) Assign(agent, slot);
                // A saved rule whose destination is unavailable must not silently hand its troops to a recipe.
                if (recipes.Count > 0 && (rules.ContainsKey(troopId) || !storedRules.ContainsKey(troopId)))
                    candidates.Add((agent, slot, FormationRecipe.FieldRole(agent), 1));
            }
            if (recipes.Count > 0)
                FormationRecipe.Fill(candidates, recipes, (agent, slot, _) => Assign(agent, slot));

            if (destinations.Count == 0) return;
            if (!ApplyMoves(__instance, mission, cards, destinations, touched, ____availableTroopTypes, temporary: false))
                InformationManager.DisplayMessage(new InformationMessage("编队预设未应用：本场 8 组无法同时保留原版布阵要求的兵类。"));
        }

        private static bool ApplyMoves(OrderOfBattleVM vm, Mission mission, OrderOfBattleFormationItemVM[] cards,
            Dictionary<Agent, Formation> destinations, HashSet<Formation> touched, List<FormationClass> available, bool temporary)
        {
            var team = mission.PlayerTeam;
            var formations = cards.Select(card => card.Formation).ToArray();
            var counts = new int[formations.Length, (int)FormationClass.NumberOfDefaultFormations];
            foreach (var formation in formations)
            {
                formation.ApplyActionOnEachUnit(agent =>
                {
                    var destination = destinations.TryGetValue(agent, out var target) ? target : formation;
                    int category = (agent.HasMount ? 2 : 0) + (agent.IsRangedCached ? 1 : 0);
                    counts[destination.Index, category]++;
                });
            }

            var currentClasses = cards.Select(card => card.GetOrderOfBattleClass()).ToArray();
            var cardOptions = formations.Select(formation => touched.Contains(formation)
                ? ClassOptions(counts, formation.Index, currentClasses[formation.Index])
                : new[] { currentClasses[formation.Index] }).ToArray();
            var plannedClasses = new DeploymentFormationClass[cards.Length];
            if (!ChooseCardClasses(0, counts, cardOptions, plannedClasses, available)) return false;
            var before = temporary ? cards.Select(ReadCard).ToArray() : null;

            // Follow the native deployment redistribution's mass-transfer lifecycle and
            // keep each slot's own orders. Agent.Formation does the actual engine bookkeeping.
            bool teleport = mission.IsTeleportingAgents;
            mission.IsTeleportingAgents = true;
            foreach (var formation in touched) formation.OnMassUnitTransferStart();
            try
            {
                try
                {
                    foreach (var move in destinations) move.Key.Formation = move.Value;
                }
                finally
                {
                    foreach (var formation in touched) formation.OnMassUnitTransferEnd();
                }
            }
            finally
            {
                mission.IsTeleportingAgents = teleport;
            }

            // Card Class/Weight setters call the stock redistribution while initialized. Update the
            // cards through the same initialization phase used when applying a saved preset.
            bool initialized = Initialized(vm);
            Initialized(vm) = false;
            try
            {
                for (int slot = 0; slot < cards.Length; slot++)
                {
                    var formation = formations[slot];
                    if (plannedClasses[slot] != currentClasses[slot])
                        cards[slot].RefreshFormation(formation, plannedClasses[slot], mustExist: true);
                    else if (touched.Contains(formation))
                        cards[slot].OnSizeChanged();
                }
            }
            finally
            {
                Initialized(vm) = initialized;
            }
            if (temporary)
            {
                refreshWeights(vm);
                refreshTroopLookup(vm);
                refreshMissingFormations(vm);
                vm.OnUnitDeployed();
            }
            foreach (var formation in touched) team.TriggerOnFormationsChanged(formation);
            team.TriggerOnFormationsChangedInDeployment();
            if (temporary)
            {
                // Native RefreshWeights can change cards outside the two transfer slots.
                if (ManualChanges.TryGetValue(mission, out var previous))
                {
                    before = previous.Restore(before);
                    ManualChanges.Remove(mission);
                }
                ManualChanges.Add(mission, new TemporaryCards(before, cards.Select(ReadCard).ToArray()));
            }
            return true;
        }

        private static DeploymentFormationClass[] ClassOptions(int[,] counts, int slot, DeploymentFormationClass current)
        {
            int infantry = counts[slot, (int)FormationClass.Infantry];
            int ranged = counts[slot, (int)FormationClass.Ranged];
            int cavalry = counts[slot, (int)FormationClass.Cavalry];
            int horseArchers = counts[slot, (int)FormationClass.HorseArcher];
            int foot = infantry + ranged;
            int mounted = cavalry + horseArchers;
            if (foot + mounted == 0) return new[] { current };

            // Native cards support both foot classes or both mounted classes, but cannot
            // display one foot and one mounted class in the same group.
            var footClass = infantry > 0
                ? ranged > 0 ? DeploymentFormationClass.InfantryAndRanged : DeploymentFormationClass.Infantry
                : DeploymentFormationClass.Ranged;
            var mountedClass = cavalry > 0
                ? horseArchers > 0 ? DeploymentFormationClass.CavalryAndHorseArcher : DeploymentFormationClass.Cavalry
                : DeploymentFormationClass.HorseArcher;
            if (mounted == 0) return new[] { footClass };
            if (foot == 0) return new[] { mountedClass };
            bool preferFoot = current == DeploymentFormationClass.Unset ? foot >= mounted :
                current == DeploymentFormationClass.Infantry || current == DeploymentFormationClass.Ranged ||
                current == DeploymentFormationClass.InfantryAndRanged;
            return preferFoot ? new[] { footClass, mountedClass } : new[] { mountedClass, footClass };
        }

        private static bool ChooseCardClasses(int slot, int[,] counts, DeploymentFormationClass[][] options,
            DeploymentFormationClass[] classes, List<FormationClass> required)
        {
            if (slot < classes.Length)
            {
                foreach (var category in options[slot])
                {
                    classes[slot] = category;
                    if (ChooseCardClasses(slot + 1, counts, options, classes, required)) return true;
                }
                return false;
            }

            foreach (var troopClass in required)
            {
                int total = 0, displayed = 0;
                bool present = false;
                for (int i = 0; i < classes.Length; i++)
                {
                    int onField = counts[i, (int)troopClass];
                    total += onField;
                    if (!classes[i].GetFormationClasses().Contains(troopClass)) continue;
                    present = true;
                    displayed += onField;
                }
                // Keep vanilla Start enabled. The weight denominator must also include
                // active units for a required class already on the field.
                if (!present || (total > 0 && displayed == 0)) return false;
            }
            return true;
        }
    }
}
