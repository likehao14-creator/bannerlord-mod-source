using System;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;
using Bannerlord.UIExtenderEx.ViewModels;
using HarmonyLib;
using SandBox.GauntletUI;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.ViewModelCollection.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace BattleFormationTools
{
    [ViewModelMixin(handleDerived: true)]
    internal sealed class FormationBoardPartyMixin : BaseViewModelMixin<PartyVM>
    {
        public FormationBoardPartyMixin(PartyVM vm) : base(vm) => vm.PropertyChangedWithBoolValue += PartyChanged;

        [DataSourceProperty]
        public bool IsFormationBoardVisible => ViewModel.PartyScreenLogic.RightOwnerParty == PartyBase.MainParty &&
            ViewModel.AreMembersRelevantOnCurrentMode && !ViewModel.IsAnyPopUpOpen;

        [DataSourceMethod]
        public void ExecuteOpenFormationBoard()
        {
            if (IsFormationBoardVisible && !InformationManager.IsAnyInquiryActive())
                FormationBoardHost.Open((GauntletPartyScreen)ScreenManager.TopScreen, ViewModel);
        }

        private void PartyChanged(object sender, PropertyChangedWithBoolValueEventArgs args)
        {
            if (args.PropertyName == nameof(PartyVM.IsAnyPopUpOpen) ||
                args.PropertyName == nameof(PartyVM.AreMembersRelevantOnCurrentMode))
                OnPropertyChanged(nameof(IsFormationBoardVisible));
        }

        public override void OnFinalize() => ViewModel.PropertyChangedWithBoolValue -= PartyChanged;
    }

    [PrefabExtension("PartyScreen", "descendant::PartyScreenWidget[@Id='PartyScreen']/Children/BrushWidget[@Id='MainPartyPanel']")]
    internal sealed class FormationBoardButton : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Append;

        [PrefabExtensionText]
        public string Button => @"
<ButtonWidget Id=""BFTOpenFormationBoard"" WidthSizePolicy=""Fixed"" HeightSizePolicy=""Fixed""
    SuggestedWidth=""132"" SuggestedHeight=""44"" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" MarginLeft=""210"" MarginTop=""30""
    Brush=""Popup.Cancel.Button.NineGrid"" DoNotPassEventsToChildren=""true"" IsVisible=""@IsFormationBoardVisible"" Command.Click=""ExecuteOpenFormationBoard"">
  <Children>
    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" DoNotAcceptEvents=""true""
        Brush=""Popup.Button.Text"" Brush.FontSize=""22"" Text=""编组预设"" />
  </Children>
</ButtonWidget>";
    }

    [PrefabExtension("PartyScreen", "descendant::BrushWidget[@Id='OtherPartyPanel']/Children/TextWidget[@Text='@OtherPartyNameLbl']")]
    internal sealed class FormationBoardLeftTitle : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Replace;

        [PrefabExtensionText]
        public string Title => @"
<ScrollingRichTextWidget WidthSizePolicy=""Fixed"" HeightSizePolicy=""Fixed""
    SuggestedWidth=""175"" SuggestedHeight=""!PartyNameLabel.Height"" HorizontalAlignment=""Left"" VerticalAlignment=""Top""
    MarginLeft=""25"" MarginTop=""7"" Brush=""Party.Text.Name"" Brush.FontSize=""28"" Text=""@OtherPartyNameLbl""
    DefaultTextHorizontalAlignment=""Left"" IsAutoScrolling=""false"" />";
    }

    internal sealed class FormationBoardHost
    {
        private static FormationBoardHost active;
        private readonly GauntletPartyScreen screen;
        private readonly GauntletLayer layer;
        private readonly GauntletMovieIdentifier movie;
        private readonly FormationBoardVM board;

        private FormationBoardHost(GauntletPartyScreen screen, PartyVM party)
        {
            this.screen = screen;
            board = new FormationBoardVM(party, Close);
            layer = new GauntletLayer("BFTFormationBoard", 210);
            movie = layer.LoadMovie("BFTFormationBoard", board);
            layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
            layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
            layer.IsFocusLayer = true;
            screen.AddLayer(layer);
            ScreenManager.TrySetFocus(layer);
        }

        internal static void Open(GauntletPartyScreen screen, PartyVM party) => active = new FormationBoardHost(screen, party);

        internal static void Install(Harmony harmony)
        {
            var screenType = typeof(GauntletPartyScreen);
            harmony.Patch(AccessTools.DeclaredMethod(screenType, "OnFrameTick", new[] { typeof(float) }),
                prefix: new HarmonyMethod(typeof(FormationBoardHost), nameof(Tick)));
            var methods = screenType.GetInterfaceMap(typeof(IGameStateListener));
            foreach (var name in new[] { nameof(IGameStateListener.OnDeactivate), nameof(IGameStateListener.OnFinalize) })
            {
                var index = Array.FindIndex(methods.InterfaceMethods, method => method.Name == name);
                harmony.Patch(methods.TargetMethods[index],
                    prefix: new HarmonyMethod(typeof(FormationBoardHost), nameof(LeavePartyScreen)));
            }
        }

        private static bool Tick(GauntletPartyScreen __instance)
        {
            if (active?.screen != __instance) return true;
            if (ScreenManager.FocusedLayer == active.layer && !Input.IsOnScreenKeyboardActive &&
                active.layer.Input.IsHotKeyReleased("Exit"))
            {
                if (active.layer.IsFocusedOnInput()) active.layer.UIContext.EventManager.FocusedWidget = null;
                else active.Close();
            }
            return false;
        }

        internal static void CloseActive() => active?.Close();

        private static void LeavePartyScreen(GauntletPartyScreen __instance)
        {
            if (active?.screen == __instance) active.Close();
        }

        private void Close()
        {
            active = null;
            layer.IsFocusLayer = false;
            ScreenManager.TryLoseFocus(layer);
            layer.InputRestrictions.ResetInputRestrictions();
            layer.ReleaseMovie(movie);
            screen.RemoveLayer(layer);
            board.OnFinalize();
        }
    }
}
