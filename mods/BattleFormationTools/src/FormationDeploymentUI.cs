using System.Linq;
using System.Runtime.CompilerServices;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;
using Bannerlord.UIExtenderEx.ViewModels;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.MountAndBlade.ViewModelCollection;
using TaleWorlds.MountAndBlade.ViewModelCollection.OrderOfBattle;
using TaleWorlds.ScreenSystem;

namespace BattleFormationTools
{
    [ViewModelMixin(handleDerived: true)]
    internal sealed class FormationDeploymentMixin : BaseViewModelMixin<OrderOfBattleVM>
    {
        public FormationDeploymentMixin(OrderOfBattleVM vm) : base(vm) => vm.PropertyChangedWithBoolValue += OnEnabled;

        [DataSourceProperty]
        public bool BFTDeploymentVisible => ViewModel.IsEnabled && FormationPresetDeployment.Supports(Mission.Current);

        [DataSourceMethod]
        public void ExecuteBFTDeployment()
        {
            if (!BFTDeploymentVisible || !SubModule.AllowTransferInput || ViewModel.HasSelectedHeroes ||
                ViewModel.IsAnyClassSelectionEnabled()) return;
            var mission = Mission.Current;
            FormationDeploymentUI.Open(mission, ViewModel);
        }

        private void OnEnabled(object sender, PropertyChangedWithBoolValueEventArgs args)
        {
            if (args.PropertyName == nameof(OrderOfBattleVM.IsEnabled))
                OnPropertyChangedWithValue(BFTDeploymentVisible, nameof(BFTDeploymentVisible));
        }

        public override void OnFinalize() => ViewModel.PropertyChangedWithBoolValue -= OnEnabled;
    }

    [ViewModelMixin(handleDerived: true)]
    internal sealed class FormationDeploymentCardMixin : BaseViewModelMixin<OrderOfBattleFormationItemVM>
    {
        private string cachedSummary;

        public FormationDeploymentCardMixin(OrderOfBattleFormationItemVM vm) : base(vm) =>
            vm.PropertyChangedWithIntValue += OnCountChanged;

        [DataSourceProperty]
        public bool BFTCardVisible => ViewModel.Formation != null && FormationPresetDeployment.Supports(Mission.Current);

        [DataSourceProperty]
        public string BFTCardSummary
        {
            get
            {
                if (!BFTCardVisible) return string.Empty;
                return cachedSummary ?? (cachedSummary = ComputeSummary());
            }
        }

        private string ComputeSummary()
        {
                int slot = ViewModel.Formation.Index;
                var names = FormationPresetStore.GetNames();
                var rules = FormationPresetStore.GetAll().Values;
                int fixedCount = rules.SelectMany(rule => rule.Quotas).Where(quota => quota.Key == slot).Sum(quota => quota.Value);
                bool hasRemainder = rules.Any(rule => rule.RemainderSlot == slot);
                string planned = hasRemainder ? fixedCount == 0 ? "归队" : $"{fixedCount}+归队" : fixedCount.ToString();
                string title = names.TryGetValue(slot, out string name) ? name : $"第 {slot + 1} 队";
                if (FormationPresetStore.GetRecipes().TryGetValue(slot, out var recipe))
                {
                    int shields = 0, pikes = 0;
                    ViewModel.Formation.ApplyActionOnEachUnit(agent =>
                    {
                        if (agent.IsHero || agent.Health <= 0) return;
                        var role = FormationRecipe.FieldRole(agent);
                        if (role == FormationEquipmentRole.ShieldInfantry) shields++;
                        if (role == FormationEquipmentRole.ShieldlessPike) pikes++;
                    });
                    return $"{title} · {recipe.Summary(shields, pikes)}";
                }
                return $"{title} · 预设 {planned} / 实到 {ViewModel.TroopCount}";
        }

        private void OnCountChanged(object sender, PropertyChangedWithIntValueEventArgs args)
        {
            if (args.PropertyName == nameof(OrderOfBattleFormationItemVM.TroopCount))
            {
                cachedSummary = null;
                OnPropertyChanged(nameof(BFTCardVisible));
                OnPropertyChanged(nameof(BFTCardSummary));
            }
        }

        public override void OnFinalize() => ViewModel.PropertyChangedWithIntValue -= OnCountChanged;
    }

    [PrefabExtension("OrderOfBattle.Formation", "descendant::BrushWidget[@Id='Card']/Children/child::ButtonWidget[@Id='Canvas']")]
    internal sealed class FormationDeploymentCardSummary : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Prepend;

        [PrefabExtensionText]
        public string Header => @"
<ScrollingTextWidget Id=""BFTFormationSummary"" WidthSizePolicy=""Fixed"" SuggestedWidth=""270""
    HeightSizePolicy=""Fixed"" SuggestedHeight=""24"" HorizontalAlignment=""Center"" VerticalAlignment=""Top""
    PositionYOffset=""-22"" Brush=""Popup.Button.Text"" Brush.FontSize=""18"" Brush.FontColor=""#F1D592FF""
    IsVisible=""@BFTCardVisible"" Text=""@BFTCardSummary"" ScrollOnHoverWidget="".."" IsAutoScrolling=""false"" DoNotAcceptEvents=""true"" />";
    }

    [PrefabExtension("OrderOfBattle", "descendant::ListPanel[@Id='ActionButtons']")]
    internal sealed class FormationDeploymentButton : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Prepend;

        [PrefabExtensionText]
        public string Entry => @"
<ButtonWidget Id=""BFTDeploymentEntry"" WidthSizePolicy=""Fixed"" HeightSizePolicy=""Fixed"" SuggestedWidth=""280"" SuggestedHeight=""46"" HorizontalAlignment=""Center"" VerticalAlignment=""Bottom"" MarginBottom=""96"" Brush=""ButtonBrush2"" IsVisible=""@BFTDeploymentVisible"" DoNotPassEventsToChildren=""true"" Command.Click=""ExecuteBFTDeployment"">
  <Children><TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Brush=""Popup.Button.Text"" Brush.FontSize=""23"" Text=""编组预览 / 本场调拨"" DoNotAcceptEvents=""true""/></Children>
</ButtonWidget>";
    }

    internal sealed class FormationDeploymentUI
    {
        private static readonly ConditionalWeakTable<MissionGauntletOrderOfBattleUIHandler, FormationDeploymentUI> Panels =
            new ConditionalWeakTable<MissionGauntletOrderOfBattleUIHandler, FormationDeploymentUI>();
        private readonly MissionGauntletOrderOfBattleUIHandler owner;
        private readonly MissionScreen screen;
        private readonly GauntletLayer layer;
        private readonly GauntletMovieIdentifier movie;
        private readonly BFTDeploymentVM panel;

        internal static void Install(Harmony harmony)
        {
            void Patch(string method, string prefix) => harmony.Patch(
                AccessTools.DeclaredMethod(typeof(MissionGauntletOrderOfBattleUIHandler), method),
                prefix: new HarmonyMethod(typeof(FormationDeploymentUI), prefix));
            Patch(nameof(MissionGauntletOrderOfBattleUIHandler.OnMissionScreenTick), nameof(TickPanel));
            Patch(nameof(MissionGauntletOrderOfBattleUIHandler.OnEscape), nameof(EscapePanel));
            Patch("DestroyView", nameof(DestroyPanel));
        }

        internal static void Open(Mission mission, OrderOfBattleVM vm)
        {
            var handler = mission.GetMissionBehavior<MissionGauntletOrderOfBattleUIHandler>();
            var screen = handler.MissionScreen;
            if (Panels.TryGetValue(handler, out _) || mission.IsOrderMenuOpen || screen.IsPhotoModeEnabled ||
                ((IMissionScreen)screen).GetDisplayDialog()) return;
            Panels.Add(handler, new FormationDeploymentUI(handler, screen, mission, vm));
        }

        private FormationDeploymentUI(MissionGauntletOrderOfBattleUIHandler owner, MissionScreen screen,
            Mission mission, OrderOfBattleVM vm)
        {
            this.owner = owner;
            this.screen = screen;
            panel = new BFTDeploymentVM(mission, vm, Close);
            layer = new GauntletLayer("BattleFormationTools.Deployment", 200);
            movie = layer.LoadMovie("BFTDeploymentPanel", panel);
            layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("OrderOfBattleHotKeyCategory"));
            layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
            layer.IsFocusLayer = true;
            screen.AddLayer(layer);
            screen.SetDisplayDialog(true);
            ScreenManager.TrySetFocus(layer);
        }

        private void Close()
        {
            Panels.Remove(owner);
            layer.IsFocusLayer = false;
            ScreenManager.TryLoseFocus(layer);
            layer.InputRestrictions.ResetInputRestrictions();
            layer.ReleaseMovie(movie);
            screen.RemoveLayer(layer);
            screen.SetDisplayDialog(false);
            panel.OnFinalize();
        }

        private static bool TickPanel(MissionGauntletOrderOfBattleUIHandler __instance)
        {
            if (!Panels.TryGetValue(__instance, out var open)) return true;
            if (ScreenManager.FocusedLayer == open.layer && !Input.IsOnScreenKeyboardActive &&
                open.layer.Input.IsHotKeyReleased("Exit"))
                open.Close();
            return false;
        }

        private static bool EscapePanel(MissionGauntletOrderOfBattleUIHandler __instance, ref bool __result)
        {
            if (!Panels.TryGetValue(__instance, out var open)) return true;
            open.Close();
            __result = true;
            return false;
        }

        internal static void CloseForMission(Mission mission)
        {
            var owner = mission.GetMissionBehavior<MissionGauntletOrderOfBattleUIHandler>();
            if (owner != null) DestroyPanel(owner);
        }

        private static void DestroyPanel(MissionGauntletOrderOfBattleUIHandler __instance)
        {
            if (Panels.TryGetValue(__instance, out var open)) open.Close();
        }
    }
}
