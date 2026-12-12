using System;
using System.Collections.Generic;
using System.Linq;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using System.Runtime.CompilerServices;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.ViewModelCollection.Order;

namespace BattleFormationTools
{
    [ViewModelMixin(handleDerived: true)]
    internal sealed class ShieldTransferMixin : BaseViewModelMixin<MissionOrderTroopControllerVM>
    {
        internal static readonly ConditionalWeakTable<MissionOrderTroopControllerVM, ShieldTransferMixin> Instances =
            new ConditionalWeakTable<MissionOrderTroopControllerVM, ShieldTransferMixin>();

        private List<Agent> candidates;
        private Agent[] preview;
        private Formation source;
        private string message;

        public ShieldTransferMixin(MissionOrderTroopControllerVM vm) : base(vm)
        {
            Instances.Add(vm, this);
            vm.PropertyChangedWithBoolValue += OnTransferChanged;
            vm.PropertyChangedWithIntValue += OnQuantityChanged;
        }

        public override void OnFinalize()
        {
            ViewModel.PropertyChangedWithBoolValue -= OnTransferChanged;
            ViewModel.PropertyChangedWithIntValue -= OnQuantityChanged;
            Instances.Remove(ViewModel);
        }

        private static bool IsSupported(Mission mission) =>
            mission != null && !GameNetwork.IsMultiplayerOrReplay && mission.IsFieldBattle &&
            mission.Mode == MissionMode.Battle && !mission.IsMissionEnding && mission.PlayerTeam?.IsPlayerGeneral == true;

        [DataSourceProperty]
        public bool ShieldTransferVisible => ShieldTransferGcm.IsAvailable && ViewModel.IsTransferActive && IsSupported(Mission.Current);

        [DataSourceProperty]
        public string ShieldTransferButton => IsFiltering ? "恢复普通调拨" : "盾戳选兵";

        [DataSourceProperty]
        public string ShieldTransferSummary => message ?? (IsFiltering
            ? $"可调 {candidates.Count} 人 · 第 {source.Index + 1} 队调出 {preview.Length} 人"
            : "筛选有完好盾牌、能单手持矛突刺的步兵");

        internal bool IsFiltering => candidates != null;

        [DataSourceMethod]
        public void ExecuteShieldTransferFilter()
        {
            var mission = Mission.Current;
            if (!ShieldTransferVisible || !SubModule.AllowTransferInput) return;
            if (IsFiltering)
            {
                ResetFilter();
                return;
            }
            var controller = mission.PlayerTeam.PlayerOrderController;
            if (controller.SelectedFormations.Count != 1 ||
                !CanCommand(controller, mission.PlayerTeam, controller.SelectedFormations[0]) ||
                !controller.IsFormationSelectable(controller.SelectedFormations[0]))
            {
                message = "请只选一支自己能指挥的来源队";
                Notify();
                return;
            }
            source = controller.SelectedFormations[0];
            candidates = FindCandidates(source);
            var vm = ViewModel;
            ApplyPreview(Math.Min(vm.TransferValue, candidates.Count));
        }

        internal void RefreshTarget()
        {
            if (!IsFiltering) return;
            var vm = ViewModel;
            var controller = source.Team.PlayerOrderController;
            var target = ChosenTarget();
            vm.IsTransferValid = vm.TransferValue > 0 && target != null && CanCommand(controller, source.Team, target);
            message = candidates.Count == 0 ? "这一队没有可调的盾矛兵" :
                target != null && !CanCommand(controller, source.Team, target) ? "请选择自己能指挥的目标槽" : null;
            Notify();
        }

        internal void ResetFilter()
        {
            if (!IsFiltering)
            {
                if (message != null)
                {
                    message = null;
                    Notify();
                }
                return;
            }
            Clear();
            var vm = ViewModel;
            var controller = Mission.Current.PlayerTeam.PlayerOrderController;
            int count = vm.TroopList.Where(t => t.IsSelected).Sum(t => t.CurrentMemberCount);
            var target = ChosenTarget();
            vm.TransferMaxValue = count;
            vm.TransferValue = count;
            vm.IsTransferValid = target != null && !controller.IsFormationListening(target);
            Notify();
        }

        internal void Confirm(Action transferFinished)
        {
            var vm = ViewModel;
            var mission = Mission.Current;
            if (!ShieldTransferVisible || !SubModule.AllowTransferInput) return;
            var team = mission.PlayerTeam;
            var controller = team.PlayerOrderController;
            var target = ChosenTarget();
            if (controller.SelectedFormations.Count != 1 || controller.SelectedFormations[0] != source ||
                !CanCommand(controller, team, source) || !controller.IsFormationSelectable(source))
            {
                message = "来源队已变动，请关闭调拨后重新选择";
                Notify();
                return;
            }
            if (target == null || target == source || !CanCommand(controller, team, target))
            {
                message = "请选择自己能指挥的其他编队";
                Notify();
                return;
            }
            var live = FindCandidates(source);
            var selection = preview;
            if (!ShieldTransferSelection.StillEligible(selection, live))
            {
                int requested = vm.TransferValue;
                candidates = live;
                ApplyPreview(Math.Min(requested, live.Count));
                if (preview.Length > 0) message = $"名单已更新 · 可调 {live.Count} 人 · 再确认调拨 {preview.Length} 人";
                Notify();
                return;
            }
            if (selection.Length == 0) return;

            var roster = new List<Agent>();
            source.ApplyActionOnEachUnit(roster.Add);
            var excluded = ShieldTransferSelection.Exclude(roster, selection);
            var from = source;
            bool hasRts = FormationRts.IsActive(mission);
            if (hasRts && target.CountOfUnits == 0) FormationRts.PrepareEmptyTarget(target);

            // Keep the native mass-transfer, copy-orders, query expiry and order-issued chain.
            vm.IsTransferActive = false;
            controller.TransferUnitWithPriorityFunction(target, selection.Length, hasShield: true, hasSpear: true,
                hasThrown: false, isHeavy: false, isRanged: false, isMounted: false, excludeBannerman: true, excludedAgents: excluded);
            for (int i = vm.TroopList.Count - 1; i >= 0; i--)
                if (!vm.TroopList[i].ContainsDeadTroop && vm.TroopList[i].CurrentMemberCount == 0)
                    vm.TroopList.RemoveAt(i);
            var moved = selection.Where(agent => agent.Formation == target).ToArray();
            if (hasRts) FormationRts.ApplyTargetModes(target, moved);
            transferFinished?.Invoke();
            vm.UpdateTroops();
            InformationManager.DisplayMessage(new InformationMessage(moved.Length == selection.Length
                ? $"盾戳调拨：{moved.Length} 人从第 {from.Index + 1} 队调入第 {target.Index + 1} 队"
                : $"盾戳调拨：原版只移交了 {moved.Length}/{selection.Length} 人，请核对队伍人数"));
        }

        private static bool CanCommand(OrderController controller, Team team, Formation formation) =>
            formation.Team == team && formation.Index >= 0 && formation.Index < 8 &&
            (controller.Owner == null || formation.PlayerOwner == controller.Owner);

        private static List<Agent> FindCandidates(Formation formation)
        {
            var bearers = MissionGameModels.Current.BattleBannerBearersModel.GetFormationBannerBearers(formation);
            return formation.UnitsWithoutLooseDetachedOnes.Cast<Agent>()
                .Where(agent => agent.Formation == formation && agent.IsActive() && agent.Health > 0 &&
                    agent.IsHuman && agent.IsAIControlled && !agent.IsPlayerControlled && !agent.IsMainAgent &&
                    !agent.IsHero && agent != formation.Captain && agent.Banner == null && !bearers.Contains(agent) &&
                    agent.MountAgent == null && !agent.IsRunningAway && !agent.IsDetachedFromFormation &&
                    !agent.IsUsingGameObject && ShieldTransferGcm.Matches(agent))
                .OrderBy(agent => agent.Index).ToList();
        }

        private Formation ChosenTarget() => ViewModel.TransferTargetList.SingleOrDefault(t => t.IsSelected)?.Formation;

        private void ApplyPreview(int count)
        {
            var vm = ViewModel;
            vm.TransferMaxValue = candidates.Count;
            vm.TransferValue = count;
            preview = ShieldTransferSelection.First(candidates, vm.TransferValue);
            RefreshTarget();
        }

        private void OnTransferChanged(object sender, PropertyChangedWithBoolValueEventArgs args)
        {
            if (args.PropertyName != nameof(MissionOrderTroopControllerVM.IsTransferActive)) return;
            Clear();
            Notify();
            OnPropertyChangedWithValue(ShieldTransferVisible, nameof(ShieldTransferVisible));
        }

        private void OnQuantityChanged(object sender, PropertyChangedWithIntValueEventArgs args)
        {
            if (args.PropertyName != nameof(MissionOrderTroopControllerVM.TransferValue) || !IsFiltering) return;
            preview = ShieldTransferSelection.First(candidates, args.Value);
            RefreshTarget();
        }

        private void Clear()
        {
            candidates = null;
            preview = null;
            source = null;
            message = null;
        }

        private void Notify()
        {
            OnPropertyChangedWithValue(ShieldTransferButton, nameof(ShieldTransferButton));
            OnPropertyChangedWithValue(ShieldTransferSummary, nameof(ShieldTransferSummary));
        }
    }
}
