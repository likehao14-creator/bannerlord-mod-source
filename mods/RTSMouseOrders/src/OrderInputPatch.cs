using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RTSCamera.CommandSystem.Orders;
using RTSCamera.Logic;
using RTSCamera.View;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.GauntletUI;
using TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer;
using TaleWorlds.MountAndBlade.View.MissionViews.Order;
using TaleWorlds.MountAndBlade.ViewModelCollection;
using TaleWorlds.MountAndBlade.ViewModelCollection.Order;
using TaleWorlds.MountAndBlade.ViewModelCollection.Order.Visual;
using TaleWorlds.ScreenSystem;

namespace RTSMouseOrders
{
    [HarmonyPatch]
    internal static class OrderInputPatch
    {
        private static readonly Func<GauntletOrderUIHandler, VisualOrderExecutionParameters> GetTarget =
            AccessTools.MethodDelegate<Func<GauntletOrderUIHandler, VisualOrderExecutionParameters>>(
                AccessTools.DeclaredMethod(typeof(GauntletOrderUIHandler), "GetVisualOrderExecutionParameters"));
        private static OrderWheel _wheel;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GauntletOrderUIHandler), nameof(GauntletOrderUIHandler.OnMissionScreenTick))]
        private static void BeforeScreenTick(GauntletOrderUIHandler __instance, MissionOrderVM ____dataSource,
            GauntletLayer ____gauntletLayer, OrderTroopPlacer ____orderTroopPlacer)
        {
            if (!(__instance is MissionGauntletSingleplayerOrderUIHandler) || ____dataSource == null)
                return;
            if (_wheel?.Owner != __instance)
            {
                var rts = __instance.Mission.GetMissionBehavior<RTSCameraLogic>();
                if (rts == null || __instance.Mission.IsNavalBattle)
                    return;
                Deactivate();
                _wheel = new OrderWheel(__instance);
            }

            bool pressed = __instance.Input.IsKeyPressed(InputKey.RightMouseButton);
            bool trackingClick = !_wheel.IsOpen && (pressed || _wheel.IsPending);
            bool eligible = trackingClick && IsEligible(__instance, ____dataSource, ____gauntletLayer, ____orderTroopPlacer);
            _wheel.BeforeTick(eligible, pressed, trackingClick && Input.IsKeyDown(InputKey.RightMouseButton),
                trackingClick && __instance.Input.IsKeyReleased(InputKey.RightMouseButton));
        }

        [HarmonyPostfix]
        [HarmonyAfter("RTSCameraPatch", "RTSCommandPatch")]
        [HarmonyPatch(typeof(GauntletOrderUIHandler), nameof(GauntletOrderUIHandler.OnMissionScreenTick))]
        private static void AfterScreenTick(GauntletOrderUIHandler __instance, MissionOrderVM ____dataSource,
            GauntletLayer ____gauntletLayer, OrderTroopPlacer ____orderTroopPlacer)
        {
            if (_wheel?.Owner != __instance)
                return;

            if (_wheel.WantsOpen || _wheel.IsOpen)
                _wheel.AfterTick(____dataSource, IsEligible(__instance, ____dataSource, ____gauntletLayer, ____orderTroopPlacer), GetTarget);
        }

        private static bool IsEligible(GauntletOrderUIHandler owner, MissionOrderVM vm, GauntletLayer layer, OrderTroopPlacer placer)
        {
            if (owner.Mission.Mode != MissionMode.Battle || !owner.IsValidForTick ||
                BannerlordConfig.HideBattleUI || Input.IsGamepadActive || !layer.IsActive ||
                !vm.IsToggleOrderShown || vm.IsAnyOrderSetActive ||
                vm.TroopController.IsTransferActive || vm.OrderController.SelectedFormations.Count == 0 ||
                RTSCommandVisualOrder.OrderToSelectTarget != SelectTargetMode.None)
                return false;

            var screen = owner.MissionScreen;
            if (ScreenManager.TopScreen != screen || !screen.IsMissionTickable ||
                ((IMissionScreen)screen).GetDisplayDialog() ||
                (ScreenManager.FocusedLayer != null && ScreenManager.FocusedLayer != screen.SceneLayer &&
                    ScreenManager.FocusedLayer != layer) ||
                (screen.IsRadialMenuActive && !_wheel.IsOpen))
                return false;

            var rts = owner.Mission.GetMissionBehavior<RTSCameraLogic>();
            var camera = owner.Mission.GetMissionBehavior<FlyCameraMissionView>();
            return rts.SwitchFreeCameraLogic.IsSpectatorCamera && !camera.LockToAgent &&
                owner.CursorState == MissionOrderVM.CursorStates.Move &&
                !placer.IsDrawingForced && !placer.IsDrawingFacing && !placer.IsDrawingForming &&
                (_wheel.IsOpen || (!IsInterleavedButton(InputKey.LeftMouseButton) && !IsInterleavedButton(InputKey.MiddleMouseButton)));
        }

        private static bool IsInterleavedButton(InputKey key) => Input.IsKeyDown(key) || Input.IsKeyReleased(key);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(FlyCameraMissionView), "HandleRotateInput")]
        private static bool AllowCameraRotation(FlyCameraMissionView __instance) =>
            _wheel == null || !_wheel.IsOpen || _wheel.Owner.Mission != __instance.Mission;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GauntletOrderUIHandler), nameof(GauntletOrderUIHandler.OnEscape))]
        private static bool CancelWithEscape(GauntletOrderUIHandler __instance, ref bool __result)
        {
            if (_wheel?.Owner != __instance || !_wheel.IsOpen)
                return true;
            _wheel.Cancel();
            __result = true;
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GauntletOrderUIHandler), nameof(GauntletOrderUIHandler.OnMissionScreenDeactivate))]
        private static void OnDeactivated(GauntletOrderUIHandler __instance)
        {
            if (_wheel?.Owner == __instance)
                Deactivate();
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(MissionGauntletSingleplayerOrderUIHandler), nameof(MissionGauntletSingleplayerOrderUIHandler.OnMissionScreenFinalize))]
        private static void OnFinalized(MissionGauntletSingleplayerOrderUIHandler __instance) => OnDeactivated(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ScreenManager), nameof(ScreenManager.OnGameWindowFocusChange))]
        private static void OnGameWindowFocusChange(bool __0)
        {
            if (!__0)
                _wheel?.Cancel();
        }

        internal static void Deactivate()
        {
            _wheel?.Cancel();
            _wheel = null;
        }

        private static bool WasNativeRightReleased(IInputContext input, InputKey key, GauntletOrderUIHandler owner) =>
            (_wheel?.Owner != owner || (!_wheel.IsOpen && !_wheel.WantsOpen)) && input.IsKeyReleased(key);

        [HarmonyTranspiler]
        [HarmonyAfter("RTSCameraPatch", "RTSCommandPatch")]
        [HarmonyPatch(typeof(GauntletOrderUIHandler), "TickInput")]
        internal static IEnumerable<CodeInstruction> GuardNativeRightRelease(IEnumerable<CodeInstruction> instructions)
        {
            var codes = instructions.ToList();
            MethodInfo release = AccessTools.DeclaredMethod(typeof(IInputContext), nameof(IInputContext.IsKeyReleased));
            int index = Enumerable.Range(1, codes.Count - 1).Single(i =>
                codes[i - 1].LoadsConstant((long)InputKey.RightMouseButton) && codes[i].Calls(release));
            var loadOwner = new CodeInstruction(OpCodes.Ldarg_0);
            loadOwner.labels.AddRange(codes[index].labels);
            loadOwner.blocks.AddRange(codes[index].blocks);
            codes[index] = new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(OrderInputPatch), nameof(WasNativeRightReleased)));
            codes.Insert(index, loadOwner);
            return codes;
        }
    }
}
