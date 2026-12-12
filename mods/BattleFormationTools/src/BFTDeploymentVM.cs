using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.ViewModelCollection.OrderOfBattle;

namespace BattleFormationTools
{
    public sealed class BFTDeploymentVM : ViewModel
    {
        private readonly Mission mission;
        private readonly OrderOfBattleVM owner;
        private readonly OrderOfBattleFormationItemVM[] cards;
        private readonly Action close;
        private readonly IReadOnlyDictionary<string, FormationPreset> rules;
        private readonly IReadOnlyDictionary<int, string> names;
        private readonly TroopRoster roster;
        private int sourceSlot;
        private int targetSlot = -1;
        private BFTDeploymentTroopVM focused;
        private int sourceCount;
        private string status = "勾选要调拨的兵种，点击兵名可调整该行人数。";

        internal BFTDeploymentVM(Mission mission, OrderOfBattleVM owner, Action close)
        {
            this.mission = mission;
            this.owner = owner;
            this.close = close;
            cards = FormationPresetDeployment.Cards(owner);
            rules = FormationPresetStore.GetAll();
            names = FormationPresetStore.GetNames();
            roster = MobileParty.MainParty.MemberRoster;
            sourceSlot = Array.FindIndex(cards, card => card.Formation.CountOfUnits > 0 &&
                FormationPresetDeployment.CanUseSlot(mission, card.Formation));
            if (sourceSlot < 0) sourceSlot = 0;
            RefreshPanel();
        }

        [DataSourceProperty] public MBBindingList<BFTDeploymentSlotVM> SourceSlots { get; } = new MBBindingList<BFTDeploymentSlotVM>();
        [DataSourceProperty] public MBBindingList<BFTDeploymentSlotVM> TargetSlots { get; } = new MBBindingList<BFTDeploymentSlotVM>();
        [DataSourceProperty] public string SourceLabel => $"{SlotName(sourceSlot)}   实到 {sourceCount} 人";
        [DataSourceProperty] public MBBindingList<BFTDeploymentTroopVM> Troops { get; } = new MBBindingList<BFTDeploymentTroopVM>();
        [DataSourceProperty] public bool HasNoTroops => Troops.Count == 0;
        [DataSourceProperty] public int QuantityMax => Math.Max(1, focused?.Candidates.Length ?? 0);
        [DataSourceProperty] public bool HasFocusedTroop => focused != null;
        [DataSourceProperty] public bool CanChooseQuantity => QuantityMax > 1;
        [DataSourceProperty] public bool ShowSingleUnitHint => HasFocusedTroop && !CanChooseQuantity;
        [DataSourceProperty] public string SingleUnitHint => "该兵种仅 1 人可调，右侧选目标队后确认";
        [DataSourceProperty] public bool CanDecrease => Quantity > 1;
        [DataSourceProperty] public bool CanIncrease => Quantity < QuantityMax && HasFocusedTroop;
        [DataSourceProperty] public bool CanSelectAll => Troops.Any(troop => troop.CanSelect && troop.Requested < troop.Candidates.Length);
        [DataSourceProperty] public bool CanClear => SelectedCount > 0;
        [DataSourceProperty] public bool CanApply => targetSlot >= 0 && CanClear && FormationPresetDeployment.Supports(mission);
        [DataSourceProperty] public string QuantityLabel => focused == null ? "请选择兵种" : $"{Quantity} / {QuantityMax} 人";
        [DataSourceProperty] public string EditingLabel => focused == null ? "" : $"正在调整：{focused.Name}";
        [DataSourceProperty] public string TransferLabel => targetSlot >= 0
            ? $"第 {sourceSlot + 1} 队 → 第 {targetSlot + 1} 队   共 {SelectedCount} 人"
            : $"第 {sourceSlot + 1} 队   已选 {SelectedCount} 人";
        [DataSourceProperty] public string Status => status;

        private int SelectedCount => Troops.Sum(troop => troop.Requested);
        private Agent[] SelectedAgents() => Troops.SelectMany(troop => troop.Candidates.Take(troop.Requested)).ToArray();

        [DataSourceProperty]
        public int Quantity
        {
            get => focused?.Requested ?? 0;
            set
            {
                if (focused == null) return;
                int adjusted = Math.Max(1, Math.Min(value, focused.Candidates.Length));
                if (Quantity == adjusted) return;
                focused.SetRequested(adjusted);
                NotifyQuantity();
            }
        }

        public void ExecuteDecrease() => Quantity--;
        public void ExecuteIncrease() => Quantity++;
        public void ExecuteAll() => Quantity = QuantityMax;
        public void ExecuteSelectAllTroops()
        {
            foreach (var troop in Troops.Where(row => row.CanSelect)) troop.SetRequested(troop.Candidates.Length);
            FocusTroop(focused ?? Troops.FirstOrDefault(row => row.CanSelect));
        }

        public void ExecuteClearTroops()
        {
            foreach (var troop in Troops.Where(row => row.IsSelected)) troop.SetRequested(0);
            FocusTroop(null);
        }

        public void ExecuteClose() => close();

        public void ExecuteApply()
        {
            if (!CanApply) return;
            var source = cards[sourceSlot].Formation;
            var target = cards[targetSlot].Formation;
            if (!FormationPresetDeployment.CanUseSlot(mission, source) || !FormationPresetDeployment.CanUseSlot(mission, target))
            {
                targetSlot = -1;
                status = "可指挥的队伍已变化，请重新选择。";
                RefreshPanel();
                return;
            }
            var selected = SelectedAgents();
            if (!ShieldTransferSelection.StillEligible(selected, EligibleUnits(source, LiveUnits(source))))
            {
                status = "所选士兵已不在可调名单中，请重新选择。";
                RefreshPanel();
                return;
            }
            if (!FormationPresetDeployment.TransferInThisBattle(owner, mission, cards, selected, source, target))
            {
                status = "原版布阵仍需要这些兵类。请选择其他目标队或减少调拨人数。";
                OnPropertyChanged(nameof(Status));
                Debug.Print($"[BattleFormationTools] Deployment transfer refused: {sourceSlot + 1} -> {targetSlot + 1}, {selected.Length} unit(s); native class requirements.");
                return;
            }
            var detail = string.Join(", ", Troops.Where(row => row.IsSelected).Select(row => $"{row.TroopId} x{row.Requested}"));
            Debug.Print($"[BattleFormationTools] Deployment transfer: {sourceSlot + 1} -> {targetSlot + 1}, {selected.Length} unit(s): {detail}.");
            status = $"已把 {selected.Length} 人从第 {sourceSlot + 1} 队调入第 {targetSlot + 1} 队。";
            RefreshPanel();
        }

        private string SlotName(int slot) => names.TryGetValue(slot, out string name) ? $"{slot + 1} 队 · {name}" : $"{slot + 1} 队";

        private void SelectSource(int slot)
        {
            if (sourceSlot == slot) return;
            sourceSlot = slot;
            if (targetSlot == slot) targetSlot = -1;
            status = "已切换来源队。";
            RefreshPanel();
        }

        private void SelectTarget(int slot)
        {
            if (slot == sourceSlot || !FormationPresetDeployment.CanUseSlot(mission, cards[slot].Formation)) return;
            targetSlot = slot;
            status = "确认后只调整本场，不改已保存的预设。";
            MarkSlots(TargetSlots, targetSlot);
            OnPropertyChanged(nameof(Status));
            NotifyQuantity();
        }

        private void ToggleTroop(BFTDeploymentTroopVM row)
        {
            if (!row.CanSelect) return;
            if (!row.IsSelected)
            {
                EditTroop(row);
                return;
            }
            row.SetRequested(0);
            FocusTroop(focused == row ? Troops.FirstOrDefault(other => other.IsSelected) : focused);
        }

        private void EditTroop(BFTDeploymentTroopVM row)
        {
            if (!row.CanSelect) return;
            if (!row.IsSelected) row.SetRequested(1);
            FocusTroop(row);
        }

        private void FocusTroop(BFTDeploymentTroopVM row)
        {
            focused?.SetFocused(false);
            focused = row;
            focused?.SetFocused(true);
            NotifyQuantity();
        }

        private void RefreshPanel()
        {
            focused = null;
            var units = cards.Select(card => LiveUnits(card.Formation)).ToArray();
            var source = cards[sourceSlot].Formation;
            sourceCount = source.CountOfUnits;
            var all = units[sourceSlot];
            var available = AvailableGroups(source, all);
            var rows = all.GroupBy(agent => agent.Character.StringId).ToDictionary(group => group.Key,
                group => (Name: group.First().Character.Name.ToString(), Actual: group.Count(), IsHero: group.First().IsHero,
                    Gear: EquipmentLabels.ForField(group.Select(agent => agent.Equipment))));
            foreach (var unit in roster.GetTroopRoster())
            {
                var id = unit.Character.StringId;
                if (!rows.ContainsKey(id) && rules.TryGetValue(id, out var rule) && ExpectsSlot(rule, sourceSlot))
                {
                    string gear = EquipmentLabels.ForPresets(unit.Character.BattleEquipments);
                    rows.Add(id, (Name: unit.Character.Name.ToString(), Actual: 0, IsHero: false,
                        Gear: gear.Length == 0 ? "" : $"配装：{gear}"));
                }
            }

            Troops.Clear();
            foreach (var entry in rows.OrderByDescending(row => row.Value.Actual).ThenBy(row => row.Value.Name))
            {
                var (name, actual, isHero, gear) = entry.Value;
                var agents = available.TryGetValue(entry.Key, out var candidates) ? candidates : Array.Empty<Agent>();
                string reason = actual == 0 ? "未在本队" : isHero ? "英雄：原版分配" : "当前不可调";
                Troops.Add(new BFTDeploymentTroopVM(entry.Key, name, actual, agents, PlanText(entry.Key), reason, gear, EditTroop, ToggleTroop));
            }

            if (targetSlot >= 0 && !FormationPresetDeployment.CanUseSlot(mission, cards[targetSlot].Formation)) targetSlot = -1;
            SourceSlots.Clear();
            TargetSlots.Clear();
            foreach (var card in cards)
            {
                var formation = card.Formation;
                int slot = formation.Index;
                string label = SlotName(slot);
                string actual = $"{formation.CountOfUnits} 人";
                var groups = units[slot].GroupBy(agent => agent.Character).OrderByDescending(group => group.Count()).ToArray();
                // Show a real troop name even when the native card only says "Infantry".
                string composition = groups.Length == 0 ? "未入场" : $"{groups[0].Key.Name} ×{groups[0].Count()}" +
                    (groups.Length > 1 ? $" 等{groups.Length}种" : "");
                SourceSlots.Add(new BFTDeploymentSlotVM(slot, label, actual, composition, true, slot == sourceSlot, SelectSource));
                bool canUse = FormationPresetDeployment.CanUseSlot(mission, formation);
                bool canReceive = slot != sourceSlot && canUse;
                string targetComposition = slot == sourceSlot ? "当前来源队（不可调入自己）" : !canUse ? "AI 托管或非玩家可控" : composition;
                TargetSlots.Add(new BFTDeploymentSlotVM(slot, label, actual, targetComposition, canReceive, slot == targetSlot, SelectTarget));
            }
            OnPropertyChanged(nameof(SourceLabel));
            OnPropertyChanged(nameof(HasNoTroops));
            OnPropertyChanged(nameof(Status));
            NotifyQuantity();
        }

        private string PlanText(string troopId)
        {
            if (!rules.TryGetValue(troopId, out var rule) || !ExpectsSlot(rule, sourceSlot)) return "—";
            int count = rule.Quotas.FirstOrDefault(entry => entry.Key == sourceSlot).Value;
            return rule.RemainderSlot == sourceSlot ? count > 0 ? $"{count}+余兵" : "余兵" : count.ToString();
        }

        private static bool ExpectsSlot(FormationPreset rule, int slot) =>
            rule.RemainderSlot == slot || rule.Quotas.Any(entry => entry.Key == slot);

        private Dictionary<string, Agent[]> AvailableGroups(Formation source, List<Agent> units)
        {
            if (!FormationPresetDeployment.CanUseSlot(mission, source)) return new Dictionary<string, Agent[]>();
            return EligibleUnits(source, units).GroupBy(agent => agent.Character.StringId)
                .ToDictionary(group => group.Key, group => group.OrderBy(agent => agent.Index).ToArray());
        }

        private IEnumerable<Agent> EligibleUnits(Formation source, List<Agent> units)
        {
            var bearers = MissionGameModels.Current.BattleBannerBearersModel.GetFormationBannerBearers(source);
            return units.Where(agent => FormationPresetDeployment.IsTransferable(mission, agent, source, bearers));
        }

        private static List<Agent> LiveUnits(Formation source)
        {
            var units = new List<Agent>();
            source.ApplyActionOnEachUnit(agent =>
            {
                if (agent.IsHuman && agent.IsActive() && agent.Health > 0) units.Add(agent);
            });
            return units;
        }

        private static void MarkSlots(IEnumerable<BFTDeploymentSlotVM> slots, int selected)
        {
            foreach (var slot in slots) slot.SetSelected(slot.Slot == selected);
        }

        private void NotifyQuantity()
        {
            OnPropertyChanged(nameof(QuantityMax));
            OnPropertyChanged(nameof(Quantity));
            OnPropertyChanged(nameof(HasFocusedTroop));
            OnPropertyChanged(nameof(QuantityLabel));
            OnPropertyChanged(nameof(EditingLabel));
            OnPropertyChanged(nameof(CanChooseQuantity));
            OnPropertyChanged(nameof(ShowSingleUnitHint));
            OnPropertyChanged(nameof(CanDecrease));
            OnPropertyChanged(nameof(CanIncrease));
            OnPropertyChanged(nameof(CanSelectAll));
            OnPropertyChanged(nameof(CanClear));
            OnPropertyChanged(nameof(CanApply));
            OnPropertyChanged(nameof(TransferLabel));
        }
    }

    public sealed class BFTDeploymentSlotVM : ViewModel
    {
        private readonly Action<int> choose;
        internal int Slot { get; }
        [DataSourceProperty] public string Label { get; }
        [DataSourceProperty] public string Actual { get; }
        [DataSourceProperty] public string Composition { get; }
        [DataSourceProperty] public bool Available { get; }
        [DataSourceProperty] public bool IsSelected { get; private set; }

        internal BFTDeploymentSlotVM(int slot, string label, string actual, string composition, bool available, bool selected, Action<int> choose)
        {
            Slot = slot;
            Label = label;
            Actual = actual;
            Composition = composition;
            Available = available;
            IsSelected = selected;
            this.choose = choose;
        }

        internal void SetSelected(bool selected)
        {
            if (IsSelected == selected) return;
            IsSelected = selected;
            OnPropertyChangedWithValue(selected, nameof(IsSelected));
        }

        public void ExecuteChoose() => choose(Slot);
    }

    public sealed class BFTDeploymentTroopVM : ViewModel
    {
        private readonly Action<BFTDeploymentTroopVM> edit;
        private readonly Action<BFTDeploymentTroopVM> toggle;
        internal string TroopId { get; }
        internal Agent[] Candidates { get; }
        internal int Requested { get; private set; }
        [DataSourceProperty] public string Name { get; }
        [DataSourceProperty] public string Plan { get; }
        [DataSourceProperty] public string GearLabels { get; }
        [DataSourceProperty] public string Actual { get; }
        [DataSourceProperty] public string Available { get; }
        [DataSourceProperty] public string RequestedText => IsSelected ? Requested.ToString() : "—";
        [DataSourceProperty] public bool CanSelect => Candidates.Length > 0;
        [DataSourceProperty] public bool IsSelected => Requested > 0;
        [DataSourceProperty] public bool IsFocused { get; private set; }

        internal BFTDeploymentTroopVM(string troopId, string name, int actual, Agent[] candidates, string plan, string lockReason, string gearLabels,
            Action<BFTDeploymentTroopVM> edit, Action<BFTDeploymentTroopVM> toggle)
        {
            TroopId = troopId;
            Name = name;
            Actual = actual.ToString();
            Candidates = candidates;
            Available = CanSelect ? candidates.Length.ToString() : lockReason;
            Plan = plan;
            GearLabels = gearLabels;
            this.edit = edit;
            this.toggle = toggle;
        }

        internal void SetRequested(int requested)
        {
            if (Requested == requested) return;
            Requested = requested;
            OnPropertyChanged(nameof(IsSelected));
            OnPropertyChanged(nameof(RequestedText));
        }

        internal void SetFocused(bool value)
        {
            if (IsFocused == value) return;
            IsFocused = value;
            OnPropertyChangedWithValue(value, nameof(IsFocused));
        }

        public void ExecuteEdit() => edit(this);
        public void ExecuteToggle() => toggle(this);
    }
}
