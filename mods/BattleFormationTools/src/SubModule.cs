using System;
using System.Collections.Generic;
using System.Linq;
using Bannerlord.UIExtenderEx;
using HarmonyLib;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ScreenSystem;

namespace BattleFormationTools
{
    public sealed class SubModule : MBSubModuleBase
    {
        private const string ModuleId = "BattleFormationTools";
        private static readonly Harmony Harmony = new Harmony("battleformationtools");
        private static UIExtender ui;
        private static bool installed;
        private bool deactivated;

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            if (!deactivated) Install();
        }

        public override void OnSubModuleActivated()
        {
            deactivated = false;
            Install();
        }

        public override void OnSubModuleDeactivated()
        {
            deactivated = true;
            if (!installed) return;
            FormationBoardHost.CloseActive();
            var mission = Mission.Current;
            if (mission != null)
            {
                FormationDeploymentUI.CloseForMission(mission);
                var behavior = mission.GetMissionBehavior<FormationPresetAuto>();
                if (behavior != null) mission.RemoveMissionBehavior(behavior);
            }
            Disable();
        }

        protected override void OnSubModuleUnloaded()
        {
            if (installed) Disable();
            // Bannerlord finalizes the screens and missions before unloading submodules.
            ui?.Deregister();
            ui = null;
            base.OnSubModuleUnloaded();
        }

        private static void Disable()
        {
            ui.Disable();
            Harmony.UnpatchAll(Harmony.Id);
            installed = false;
        }

        internal static void Install()
        {
            if (installed) return;
            FormationRts.Detect();
            var extensions = new List<Type>
            {
                typeof(FormationBoardPartyMixin), typeof(FormationBoardButton), typeof(FormationBoardLeftTitle),
                typeof(FormationDeploymentMixin), typeof(FormationDeploymentButton),
                typeof(FormationDeploymentCardMixin), typeof(FormationDeploymentCardSummary)
            };
            if (ShieldTransferGcm.Bind())
            {
                extensions.AddRange(new[] { typeof(ShieldTransferMixin), typeof(ShieldTransferRow), typeof(ShieldTransferSlider) });
                ShieldTransferPatch.Install(Harmony);
            }
            RegisterUI(extensions);
            FormationBoardHost.Install(Harmony);
            FormationDeploymentUI.Install(Harmony);
            FormationPresetDeployment.Install(Harmony);
            FormationPresetAuto.Install(Harmony);
            installed = true;
        }

        private static void RegisterUI(IEnumerable<Type> extensions)
        {
            // Use the registered runtime also when a module loader has already attached this assembly.
            ui = UIExtender.GetUIExtenderFor(ModuleId);
            if (ui == null)
            {
                ui = UIExtender.Create(ModuleId);
                ui.Register(extensions);
            }
            // A pre-registered assembly can include GCM controls even without GCM.
            ui.Disable();
            foreach (var extension in extensions) ui.Enable(extension);
        }

        public override void OnBeforeMissionBehaviorInitialize(Mission mission)
        {
            base.OnBeforeMissionBehaviorInitialize(mission);
            if (installed) FormationPresetAuto.AddToMission(mission);
        }

        internal static bool AllowTransferInput =>
            !Input.IsOnScreenKeyboardActive && !InformationManager.IsAnyInquiryActive() &&
            !ScreenManager.SortedLayers.Any(layer => layer.IsActive && !layer.IsFinalized && layer.IsFocusedOnInput());
    }
}
