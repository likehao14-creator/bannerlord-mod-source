using System;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.GauntletUI;
using TaleWorlds.MountAndBlade.ViewModelCollection.Order;
using TaleWorlds.MountAndBlade.ViewModelCollection.Order.Visual;

namespace RTSMouseOrders
{
    internal sealed class MenuEntry
    {
        internal readonly string Text;
        internal readonly string Icon;
        internal readonly OrderItemVM Order;
        internal readonly OrderSetVM Category;
        internal readonly bool IsActive;
        internal readonly bool IsPartial;

        internal MenuEntry(OrderItemVM order)
        {
            Text = order.Name;
            Icon = order.OrderIconId;
            Order = order;
            IsActive = order.IsActive;
        }

        internal MenuEntry(OrderSetVM category)
        {
            Text = category.OrderSet.StringId == "order_type_form" ? "阵型" : category.Name;
            Icon = category.OrderIconId;
            Category = category;
            IsPartial = category.Orders.Any(order => order.IsActive);
        }

        internal static bool IsCommand(OrderItemVM item) => !(item.Order is ReturnVisualOrder);
    }

    internal sealed class OrderWheel
    {
        private readonly WheelGesture _gesture = new WheelGesture();
        private RadialView _view;
        private Formation[] _formations;
        private MenuEntry[] _rootEntries;
        private OrderSetVM _selectedNativeSet;
        private VisualOrderExecutionParameters _target;

        internal GauntletOrderUIHandler Owner { get; }
        internal bool IsOpen => _view != null;
        internal bool IsPending => _gesture.IsPending;
        internal bool WantsOpen { get; private set; }

        internal OrderWheel(GauntletOrderUIHandler owner) => Owner = owner;

        internal void BeforeTick(bool eligible, bool pressed, bool down, bool released)
        {
            WantsOpen = _gesture.Step(pressed, down, released, eligible);
        }

        internal void AfterTick(MissionOrderVM vm, bool eligible, Func<GauntletOrderUIHandler, VisualOrderExecutionParameters> getTarget)
        {
            if (WantsOpen && eligible)
            {
                _target = getTarget(Owner);
                _formations = vm.OrderController.SelectedFormations.ToArray();
                _rootEntries = vm.OrderSets.Select(set => set.HasSingleOrder
                    ? (MenuEntry.IsCommand(set.SoloOrder) ? new MenuEntry(set.SoloOrder) : null)
                    : new MenuEntry(set)).Where(entry => entry != null).ToArray();
                _selectedNativeSet = vm.SelectedOrderSet;
                _view = new RadialView(Owner.MissionScreen, DescribeSelection(_formations), entry => Select(vm, entry), ShowRoot, Cancel);
                ShowRoot();
            }
            else if (IsOpen)
            {
                if (!eligible || !ReferenceEquals(vm.SelectedOrderSet, _selectedNativeSet) ||
                    !vm.OrderController.SelectedFormations.SequenceEqual(_formations))
                    Cancel();
                else
                {
                    if (Input.IsKeyReleased(InputKey.RightMouseButton))
                        _view.StepBackOrCancel();
                    _view.ApplyClick();
                }
            }
        }

        private static string DescribeSelection(Formation[] formations) =>
            formations.Length <= 3
                ? "已选：" + string.Join("、", formations.Select(f => f.FormationIndex.GetLocalizedName().ToString()))
                : "已选 " + formations.Length + " 个编组";

        private void ShowRoot() => _view.SetMenu("指挥轮盘", _rootEntries, false);

        private void Select(MissionOrderVM vm, MenuEntry entry)
        {
            if (entry.Category != null)
            {
                var entries = entry.Category.Orders.Where(MenuEntry.IsCommand)
                    .Select(item => new MenuEntry(item)).ToArray();
                _view.SetMenu(entry.Text, entries, true);
                return;
            }

            Cancel();
            entry.Order.ExecuteAction(_target);
            if (vm.TroopController.IsTransferActive)
                vm.TryCloseToggleOrder(false);
            else
                vm.SelectedOrderSet?.ExecuteDeSelect();
        }

        internal void Cancel()
        {
            _gesture.Cancel();
            WantsOpen = false;
            _view?.Close();
            _view = null;
        }
    }
}
