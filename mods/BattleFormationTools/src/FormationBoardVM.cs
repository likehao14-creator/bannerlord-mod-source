using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection.Party;
using TaleWorlds.Library;

namespace BattleFormationTools
{
    public sealed class FormationBoardVM : ViewModel
    {
        private readonly Action close;
        private readonly Dictionary<string, FormationPreset> rules;
        private readonly Dictionary<int, string> names;
        private readonly Dictionary<int, FormationRecipe> recipes;
        private readonly List<Troop> troops;
        private readonly FormationBoardTeamVM[] teams;
        private readonly Dictionary<Troop, int> picks = new Dictionary<Troop, int>();
        private Troop focused;
        private int source = FormationBoardDraft.Pool;
        private int shownTeam;
        private int filter;
        private string status;
        private string shieldTarget;
        private string pikeTarget;
        private Dictionary<Troop, int[]> preview;
        private bool confirmClassify;

        private sealed class Troop
        {
            internal Troop(PartyCharacterVM vm, FormationPreset rule)
            {
                CharacterObject character = vm.Character;
                Id = character.StringId;
                Name = character.Name.ToString();
                GearLabels = EquipmentLabels.ForPresets(character.BattleEquipments);
                Count = vm.Troop.Number;
                Slots = FormationBoardDraft.Project(rule, Count);
                Category = FormationRecipe.TroopClass(character.IsMounted, character.IsRanged);
                Role = FormationRecipe.CampaignRole(character.IsMounted, character.IsRanged, character.BattleEquipments);
                Icon = @"PartyScreen\icon_troop_type_" + (character.IsMounted
                    ? (character.IsRanged ? "horse_archer" : "cavalry")
                    : (character.IsRanged ? "bow" : "infantry"));
            }

            internal readonly string Id;
            internal readonly string Name;
            internal readonly string Icon;
            internal readonly string GearLabels;
            internal readonly int Count;
            internal readonly int Category;
            internal readonly FormationEquipmentRole Role;
            internal int[] Slots;
        }

        internal FormationBoardVM(PartyVM party, Action close)
        {
            this.close = close;
            rules = FormationPresetStore.GetAll().ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
            names = FormationPresetStore.GetNames().ToDictionary(item => item.Key, item => item.Value);
            recipes = FormationPresetStore.GetRecipes().ToDictionary(item => item.Key, item => item.Value);
            troops = party.MainPartyTroops.Where(vm => !vm.IsHero && vm.Troop.Number > 0).Select(vm =>
            {
                rules.TryGetValue(vm.Character.StringId, out var rule);
                return new Troop(vm, rule);
            }).ToList();

            teams = Enumerable.Range(0, FormationBoardDraft.Pool)
                .Select(slot => new FormationBoardTeamVM(slot, () => ShowTeam(slot))).ToArray();
            foreach (var team in teams.Take(4)) FirstTeams.Add(team);
            foreach (var team in teams.Skip(4)) SecondTeams.Add(team);
            RefreshPool();
            ShowTeam(0);
        }

        [DataSourceProperty] public MBBindingList<FormationBoardTroopVM> TroopRows { get; } = new MBBindingList<FormationBoardTroopVM>();
        [DataSourceProperty] public MBBindingList<FormationBoardTroopVM> TeamRows { get; } = new MBBindingList<FormationBoardTroopVM>();
        [DataSourceProperty] public MBBindingList<FormationBoardTeamVM> FirstTeams { get; } = new MBBindingList<FormationBoardTeamVM>();
        [DataSourceProperty] public MBBindingList<FormationBoardTeamVM> SecondTeams { get; } = new MBBindingList<FormationBoardTeamVM>();

        [DataSourceProperty] public string SoldierSummary => $"士兵 {troops.Sum(troop => troop.Count)} 人";
        [DataSourceProperty] public string PoolSummary =>
            $"交原版 {troops.Sum(troop => troop.Slots[FormationBoardDraft.Pool] - preview[troop].Sum())} 人";
        [DataSourceProperty] public string ClassifyText => confirmClassify ? "确认重排草稿" : "按四兵类重排";
        private bool AllPickedRoutedHere => picks.Count > 0 && picks.Keys.All(troop =>
            rules.TryGetValue(troop.Id, out var rule) && rule.RemainderSlot == shownTeam);
        [DataSourceProperty] public string RemainderText => AllPickedRoutedHere
            ? (picks.Count == 1 ? "取消余兵归队" : "批量取消余兵归队")
            : (picks.Count > 1 ? "所选兵种余兵归本队" : "该兵种余兵归本队");
        [DataSourceProperty] public bool CanRouteRemainder => picks.Count > 0;
        [DataSourceProperty] public bool CanRouteSingleTeam => rules.Values.Any(HasSingleFixedTeam);

        private static bool HasSingleFixedTeam(FormationPreset rule) =>
            rule.Quotas.Count == 1 && !rule.RemainderSlot.HasValue;
        [DataSourceProperty] public string ShieldTarget { get => shieldTarget; set => shieldTarget = value; }
        [DataSourceProperty] public string PikeTarget { get => pikeTarget; set => pikeTarget = value; }
        [DataSourceProperty] public string RecipeSummary => recipes.TryGetValue(shownTeam, out var recipe)
            ? recipe.Summary(PreviewCount(FormationEquipmentRole.ShieldInfantry), PreviewCount(FormationEquipmentRole.ShieldlessPike))
            : "未设补员";
        [DataSourceProperty] public bool FilterAll => filter == 0;
        [DataSourceProperty] public bool FilterPool => filter == 1;
        [DataSourceProperty] public bool FilterAssigned => filter == 2;
        [DataSourceProperty] public bool EmptyPoolList => TroopRows.Count == 0;
        [DataSourceProperty] public bool EmptyTeam => TeamRows.Count == 0;
        [DataSourceProperty] public string TeamHeading => $"第 {shownTeam + 1} 队 · {teams[shownTeam].Total}";
        [DataSourceProperty] public string TeamName
        {
            get => names.TryGetValue(shownTeam, out string name) ? name : string.Empty;
            set
            {
                if (TeamName == value) return;
                if (value.Length == 0) names.Remove(shownTeam);
                else names[shownTeam] = value;
                OnPropertyChanged(nameof(TeamName));
                RefreshCards();
            }
        }

        [DataSourceProperty] public string SelectedName => focused?.Name ?? "勾选兵种，再按需调整人数";
        [DataSourceProperty] public string SourceLabel => picks.Count == 0 ? "左侧选未分配兵员，右侧选队内兵员" :
            $"{SourceName}：已选 {picks.Count} 种 / {picks.Values.Sum()} 人";
        [DataSourceProperty] public string Status => status ?? "自动补员从左侧未手动分配的兵中挑选。";
        [DataSourceProperty] public int CountLimit => focused == null ? 1 : focused.Slots[source];
        [DataSourceProperty] public int Count
        {
            get => focused == null ? 0 : picks[focused];
            set
            {
                if (focused == null) return;
                int next = Math.Min(CountLimit, Math.Max(1, value));
                if (Count == next) return;
                picks[focused] = next;
                RefreshSelection();
            }
        }
        [DataSourceProperty] public string CountText => focused == null ? " " : $"本行 {Count} / {CountLimit} 人";
        [DataSourceProperty] public bool CanChangeCount => CountLimit > 1;
        [DataSourceProperty] public bool ShowSingleUnitHint => focused != null && !CanChangeCount;
        [DataSourceProperty] public string SingleUnitHint => "当前兵种仅 1 人可调，直接点右侧按钮调拨";
        [DataSourceProperty] public bool CanDecrease => Count > 1;
        [DataSourceProperty] public bool CanIncrease => focused != null && Count < CountLimit;
        [DataSourceProperty] public bool CanMoveToTeam => picks.Count > 0 && source != shownTeam;
        [DataSourceProperty] public bool CanReturn => picks.Count > 0 && source != FormationBoardDraft.Pool;
        [DataSourceProperty] public bool CanClear => picks.Count > 0;
        [DataSourceProperty] public bool CanSelectPool => TroopRows.Any(row => row.CanSelect);
        [DataSourceProperty] public bool CanSelectTeam => TeamRows.Any(row => row.CanSelect);

        private string SourceName => source == FormationBoardDraft.Pool ? "未分配池" : $"第 {source + 1} 队";

        public void ExecuteAll() => SetFilter(0);
        public void ExecutePool() => SetFilter(1);
        public void ExecuteAssigned() => SetFilter(2);
        public void ExecuteDecrease() => Count--;
        public void ExecuteIncrease() => Count++;
        public void ExecuteWholeStack() => Count = CountLimit;
        public void ExecuteSelectPool() => SelectAll(TroopRows, FormationBoardDraft.Pool);
        public void ExecuteSelectTeam() => SelectAll(TeamRows, shownTeam);
        public void ExecuteClearPicks()
        {
            ResetClassifyConfirmation();
            picks.Clear();
            focused = null;
            status = "已清空勾选。";
            RefreshSelection();
        }
        public void ExecuteTransfer()
        {
            if (CanMoveToTeam) Move(shownTeam);
        }
        public void ExecuteReturn()
        {
            if (CanReturn) Move(FormationBoardDraft.Pool);
        }
        public void ExecuteCancel() => close();
        public void ExecuteSave()
        {
            var savedNames = names.Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
                .ToDictionary(pair => pair.Key, pair => pair.Value.Trim());
            FormationPresetStore.SaveAll(rules, savedNames, recipes);
            close();
        }

        public void ExecuteClassify()
        {
            if (!confirmClassify && (rules.Count > 0 || recipes.Count > 0 || names.Count > 0))
            {
                confirmClassify = true;
                status = "再次点击：重排本页草稿（1 步兵、2 步射、3 骑兵、4 骑射）。";
                OnPropertyChanged(nameof(ClassifyText));
                OnPropertyChanged(nameof(Status));
                return;
            }
            confirmClassify = false;
            rules.Clear();
            recipes.Clear();
            names.Clear();
            names.Add(0, "步兵");
            names.Add(1, "步射");
            names.Add(2, "骑兵");
            names.Add(3, "骑射");
            foreach (var troop in troops)
                rules.Add(troop.Id, new FormationPreset(new[] { new KeyValuePair<int, int>(troop.Category, troop.Count) }, null));
            status = "已按四兵类重排草稿。继续细分；要给补员留兵，先退回未分配。";
            RefreshDraft();
            RefreshRecipeInputs();
            OnPropertyChanged(nameof(TeamName));
        }

        public void ExecuteToggleRemainder()
        {
            if (!CanRouteRemainder) return;
            bool remove = AllPickedRoutedHere;
            int changed = 0;
            foreach (var troop in picks.Keys)
            {
                rules.TryGetValue(troop.Id, out var previous);
                if (!remove && previous?.RemainderSlot == shownTeam) continue;
                var quotas = previous?.Quotas.Where(q => q.Key != shownTeam).ToList() ?? new List<KeyValuePair<int, int>>();
                if (remove && troop.Slots[shownTeam] > 0)
                    quotas.Add(new KeyValuePair<int, int>(shownTeam, troop.Slots[shownTeam]));
                if (remove && quotas.Count == 0) rules.Remove(troop.Id);
                else rules[troop.Id] = new FormationPreset(quotas, remove ? (int?)null : shownTeam);
                changed++;
            }
            status = remove ? $"已取消 {changed} 种兵的余兵归队，当前人数改为固定配额（未保存）。"
                : $"已设置 {changed} 种兵：其他队的固定配额优先，剩余兵员归第 {shownTeam + 1} 队（未保存）。";
            RefreshDraft();
        }

        public void ExecuteRouteSingleTeam()
        {
            var eligible = rules.Where(pair => HasSingleFixedTeam(pair.Value)).ToArray();
            if (eligible.Length == 0) return;
            foreach (var pair in eligible)
                rules[pair.Key] = new FormationPreset(pair.Value.Quotas, pair.Value.Quotas[0].Key);
            status = $"已设置 {eligible.Length} 个单队兵种：余兵自动归各自原队（未保存）。";
            RefreshDraft();
        }

        public void ExecuteSetRecipe()
        {
            bool Parse(string input, out int count) => int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out count)
                && count <= 9999;
            if (!Parse(shieldTarget, out int shields) || !Parse(pikeTarget, out int pikes))
            {
                status = "补员人数须为 0–9999 的整数。";
                OnPropertyChanged(nameof(Status));
                return;
            }
            if (shields == 0 && pikes == 0) recipes.Remove(shownTeam);
            else recipes[shownTeam] = new FormationRecipe(shields, pikes);
            status = shields == 0 && pikes == 0 ? "本队补员目标已清除。" : "已设本队补员目标（未保存）。";
            RefreshDraft();
            RefreshRecipeInputs();
        }

        private int PreviewCount(FormationEquipmentRole role) => troops.Where(troop => troop.Role == role)
            .Sum(troop => troop.Slots[shownTeam] + preview[troop][shownTeam]);

        private void RefreshRecipeInputs()
        {
            recipes.TryGetValue(shownTeam, out var recipe);
            shieldTarget = (recipe?.Shields ?? 0).ToString(CultureInfo.InvariantCulture);
            pikeTarget = (recipe?.Pikes ?? 0).ToString(CultureInfo.InvariantCulture);
            OnPropertyChanged(nameof(ShieldTarget));
            OnPropertyChanged(nameof(PikeTarget));
        }

        private void RefreshDraft()
        {
            confirmClassify = false;
            foreach (var troop in troops)
            {
                rules.TryGetValue(troop.Id, out var rule);
                troop.Slots = FormationBoardDraft.Project(rule, troop.Count);
            }
            picks.Clear();
            focused = null;
            RefreshCards();
            RefreshPool();
            RefreshTeam();
            RefreshSelection();
        }

        private void SetFilter(int value)
        {
            ResetClassifyConfirmation();
            filter = value;
            OnPropertyChanged(nameof(FilterAll));
            OnPropertyChanged(nameof(FilterPool));
            OnPropertyChanged(nameof(FilterAssigned));
            RefreshPool();
            RefreshSelection();
        }

        private void ShowTeam(int slot)
        {
            ResetClassifyConfirmation();
            shownTeam = slot;
            RefreshRecipeInputs();
            OnPropertyChanged(nameof(TeamName));
            OnPropertyChanged(nameof(CanMoveToTeam));
            RefreshCards();
            RefreshTeam();
            RefreshSelection();
        }

        private void StartSource(int from)
        {
            if (source == from) return;
            if (picks.Count > 0) status = "已切换来源，上一批勾选已清空。";
            picks.Clear();
            focused = null;
            source = from;
        }

        private void Select(Troop troop, int from, bool toggle)
        {
            ResetClassifyConfirmation();
            if (troop.Slots[from] == 0)
            {
                status = $"{troop.Name} 在第 {string.Join("、", Enumerable.Range(0, FormationBoardDraft.Pool)
                    .Where(team => troop.Slots[team] > 0).Select(team => team + 1))} 队；点队伍查看并勾选。";
                OnPropertyChanged(nameof(Status));
                return;
            }

            status = null;
            StartSource(from);
            if (toggle && picks.Remove(troop))
            {
                if (focused == troop) focused = picks.Keys.FirstOrDefault();
            }
            else
            {
                if (!picks.ContainsKey(troop)) picks.Add(troop, 1);
                focused = troop;
            }
            RefreshSelection();
        }

        private void SelectAll(IEnumerable<FormationBoardTroopVM> rows, int from)
        {
            ResetClassifyConfirmation();
            var visible = rows.Where(row => row.CanSelect).Select(row => (Troop)row.Troop).ToArray();
            if (visible.Length == 0) return;
            status = null;
            StartSource(from);
            foreach (var troop in visible) picks[troop] = troop.Slots[from];
            focused = visible[0];
            RefreshSelection();
        }

        private void ResetClassifyConfirmation()
        {
            if (!confirmClassify) return;
            confirmClassify = false;
            OnPropertyChanged(nameof(ClassifyText));
        }

        private void Move(int target)
        {
            int soldiers = picks.Values.Sum();
            int kinds = picks.Count;
            bool remainderRemoved = false;
            foreach (var pair in picks)
            {
                var troop = pair.Key;
                rules.TryGetValue(troop.Id, out var previous);
                var next = FormationBoardDraft.Move(previous, troop.Slots, source, target, pair.Value);
                if (next == null) rules.Remove(troop.Id);
                else rules[troop.Id] = next;
                remainderRemoved |= previous?.RemainderSlot.HasValue == true && next?.RemainderSlot.HasValue != true;
            }
            string targetLabel = target == FormationBoardDraft.Pool ? "未分配池" : $"第 {target + 1} 队";
            status = $"{SourceName} → {targetLabel}：{kinds} 种 / {soldiers} 人（未保存）";
            if (remainderRemoved) status += "；这些余兵改用固定配额。";

            RefreshDraft();
        }

        private void RefreshCards()
        {
            preview = troops.ToDictionary(troop => troop, _ => new int[FormationBoardDraft.Pool]);
            if (recipes.Count > 0)
                FormationRecipe.Fill(troops.SelectMany(troop => troop.Slots.Select((count, slot) =>
                    (troop, slot == FormationBoardDraft.Pool ? -1 : slot, troop.Role, count))),
                    recipes, (troop, slot, count) => preview[troop][slot] += count);
            for (int slot = 0; slot < teams.Length; slot++)
            {
                int team = slot;
                string ruleTag = BuildRuleTag(team); teams[slot].Refresh(names.TryGetValue(slot, out string name) ? name : string.Empty,
                    troops.Sum(troop => troop.Slots[team] + preview[troop][team]), slot == shownTeam, ruleTag);
            }
            OnPropertyChanged(nameof(TeamHeading));
            OnPropertyChanged(nameof(PoolSummary));
            OnPropertyChanged(nameof(RecipeSummary));
        }

        private string BuildRuleTag(int team)
        {
            bool hasRecipe = recipes.ContainsKey(team);
            bool hasRemainder = rules.Values.Any(rule => rule.RemainderSlot == team);
            if (hasRecipe && hasRemainder) return "补·余";
            if (hasRecipe) return "补员";
            if (hasRemainder) return "余兵";
            return "";
        }

        private void RefreshPool()
        {
            TroopRows.Clear();
            foreach (var troop in troops)
            {
                int free = troop.Slots[FormationBoardDraft.Pool];
                int assigned = troop.Count - free;
                if (filter == 0 || (filter == 1 && free > 0) || (filter == 2 && assigned > 0))
                    TroopRows.Add(new FormationBoardTroopVM(troop.Name, troop.Icon, troop.GearLabels, $"{troop.Count}", $"{free}", $"{assigned}",
                        FormationBoardDraft.Pool, troop, free > 0,
                        toggle => Select(troop, FormationBoardDraft.Pool, toggle)));
            }
            OnPropertyChanged(nameof(EmptyPoolList));
        }

        private void RefreshTeam()
        {
            TeamRows.Clear();
            int team = shownTeam;
            foreach (var troop in troops)
            {
                int intake = preview[troop][team];
                if (troop.Slots[team] > 0)
                {
                    bool remainder = rules[troop.Id].RemainderSlot == team;
                    TeamRows.Add(new FormationBoardTroopVM(troop.Name, troop.Icon, remainder ? "余兵归队 · " + troop.GearLabels : troop.GearLabels, $"{troop.Slots[team]} 人",
                        string.Empty, string.Empty, team, troop, true, toggle => Select(troop, team, toggle)));
                }
                if (intake > 0)
                    TeamRows.Add(new FormationBoardTroopVM(troop.Name, troop.Icon, "自动补员 · " + troop.GearLabels, $"{intake} 人",
                        string.Empty, string.Empty, team, troop, false, _ => ExplainRecipePreview()));
            }
            OnPropertyChanged(nameof(EmptyTeam));
        }

        private void ExplainRecipePreview()
        {
            status = "这是补员预览；要固定分配，请在左侧兵员池勾选。";
            OnPropertyChanged(nameof(Status));
        }

        private void RefreshSelection()
        {
            foreach (var row in TroopRows.Concat(TeamRows))
            {
                var troop = (Troop)row.Troop;
                int count = row.CanSelect && row.Source == source && picks.TryGetValue(troop, out int amount) ? amount : 0;
                row.SetSelection(count, count > 0 && troop == focused);
            }
            OnPropertyChanged(nameof(SelectedName));
            OnPropertyChanged(nameof(SourceLabel));
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(CountLimit));
            OnPropertyChanged(nameof(Count));
            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(CanChangeCount));
            OnPropertyChanged(nameof(ShowSingleUnitHint));
            OnPropertyChanged(nameof(CanDecrease));
            OnPropertyChanged(nameof(CanIncrease));
            OnPropertyChanged(nameof(CanClear));
            OnPropertyChanged(nameof(CanSelectPool));
            OnPropertyChanged(nameof(CanSelectTeam));
            OnPropertyChanged(nameof(CanMoveToTeam));
            OnPropertyChanged(nameof(CanReturn));
            OnPropertyChanged(nameof(CanRouteRemainder));
            OnPropertyChanged(nameof(RemainderText));
            OnPropertyChanged(nameof(CanRouteSingleTeam));
            OnPropertyChanged(nameof(ClassifyText));
        }
    }

    public sealed class FormationBoardTroopVM : ViewModel
    {
        private readonly Action<bool> select;
        private int requested;
        internal object Troop { get; }
        internal int Source { get; }

        internal FormationBoardTroopVM(string name, string icon, string gearLabels, string total, string free, string assigned,
            int source, object troop, bool canSelect, Action<bool> select)
        {
            Name = name;
            Icon = icon;
            GearLabels = gearLabels;
            Total = total;
            Free = free;
            Assigned = assigned;
            Source = source;
            Troop = troop;
            CanSelect = canSelect;
            this.select = select;
        }

        [DataSourceProperty] public string Name { get; }
        [DataSourceProperty] public string Icon { get; }
        [DataSourceProperty] public string GearLabels { get; }
        [DataSourceProperty] public string Total { get; }
        [DataSourceProperty] public string Free { get; }
        [DataSourceProperty] public string Assigned { get; }
        [DataSourceProperty] public bool CanSelect { get; }
        [DataSourceProperty] public bool IsSelected => requested > 0;
        [DataSourceProperty] public bool IsFocused { get; private set; }
        [DataSourceProperty] public string PickText => IsSelected ? $"选 {requested}" : "";

        public void ExecuteSelect() => select(false);
        public void ExecuteToggle() => select(true);

        internal void SetSelection(int count, bool focused)
        {
            if (count != requested)
            {
                requested = count;
                OnPropertyChanged(nameof(IsSelected));
                OnPropertyChanged(nameof(PickText));
            }
            if (IsFocused != focused)
            {
                IsFocused = focused;
                OnPropertyChanged(nameof(IsFocused));
            }
        }
    }

    public sealed class FormationBoardTeamVM : ViewModel
    {
        private readonly Action select;

        internal FormationBoardTeamVM(int slot, Action select)
        {
            Number = $"第 {slot + 1} 队";
            this.select = select;
        }

        [DataSourceProperty] public string Number { get; }
        [DataSourceProperty] public string Name { get; private set; }
        [DataSourceProperty] public string Total { get; private set; }
        [DataSourceProperty] public string RuleTag { get; private set; } = "";
        [DataSourceProperty] public bool HasRuleTag => RuleTag.Length > 0;
        [DataSourceProperty] public bool IsSelected { get; private set; }

        public void ExecuteSelect() => select();

        internal void Refresh(string name, int count, bool selected, string ruleTag)
        {
            Name = name;
            Total = $"{count} 人";
            RuleTag = ruleTag ?? "";
            IsSelected = selected;
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(Total));
            OnPropertyChanged(nameof(RuleTag));
            OnPropertyChanged(nameof(HasRuleTag));
            OnPropertyChanged(nameof(IsSelected));
        }
    }
}
