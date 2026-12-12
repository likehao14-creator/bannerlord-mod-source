using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade.View.Screens;

namespace RTSMouseOrders
{
    public sealed class WheelSlot : ViewModel
    {
        private readonly Action _click;
        private bool _highlighted;

        internal WheelSlot(string text, string icon, bool active, bool partial, Action click)
        {
            Text = text;
            Icon = icon;
            IsActive = active;
            IsPartial = partial;
            _click = click;
        }

        [DataSourceProperty] public string Text { get; }
        [DataSourceProperty] public string Icon { get; }
        [DataSourceProperty] public bool IsActive { get; }
        [DataSourceProperty] public bool IsPartial { get; }
        [DataSourceProperty] public bool Highlighted => _highlighted;

        public void ExecuteSelect() => _click();
        public void ExecuteHoverBegin() => SetHighlight(true);
        public void ExecuteHoverEnd() => SetHighlight(false);

        private void SetHighlight(bool highlighted)
        {
            _highlighted = highlighted;
            OnPropertyChangedWithValue(highlighted, nameof(Highlighted));
        }
    }

    public sealed class RadialView : ViewModel
    {
        private readonly MissionScreen _screen;
        private readonly GauntletLayer _layer;
        private readonly GauntletMovieIdentifier _movie;
        private readonly Action<MenuEntry> _select;
        private readonly Action _back;
        private readonly Action _cancel;
        private Action _pendingClick;
        private string _caption;
        private bool _canGoBack;
        private readonly string _selectedInfo;

        [DataSourceProperty] public MBBindingList<WheelSlot> Slots { get; } = new MBBindingList<WheelSlot>();
        [DataSourceProperty] public string Caption => _caption;
        [DataSourceProperty] public bool CanGoBack => _canGoBack;
        [DataSourceProperty] public string SelectedInfo => _selectedInfo;
        [DataSourceProperty] public string Hint => _canGoBack ? "右键返回 · 空白处关闭" : "左键选择 · 右键关闭";

        internal RadialView(MissionScreen screen, string selectedInfo, Action<MenuEntry> select, Action back, Action cancel)
        {
            _screen = screen;
            _selectedInfo = selectedInfo;
            _select = select;
            _back = back;
            _cancel = cancel;
            _caption = "指挥轮盘";
            _layer = new GauntletLayer("RTSMouseOrders", 19);
            _movie = _layer.LoadMovie("RTSMouseOrderWheel", this);
            _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.Mouse);
            _screen.AddLayer(_layer);
            _screen.RegisterRadialMenuObject(this);
        }

        internal void SetMenu(string caption, MenuEntry[] entries, bool canGoBack)
        {
            _caption = caption;
            _canGoBack = canGoBack;
            OnPropertyChangedWithValue(caption, nameof(Caption));
            OnPropertyChangedWithValue(canGoBack, nameof(CanGoBack));
            OnPropertyChanged(nameof(Hint));
            foreach (var slot in Slots)
                slot.OnFinalize();
            Slots.Clear();
            foreach (var entry in entries)
                Slots.Add(new WheelSlot(entry.Text, entry.Icon, entry.IsActive, entry.IsPartial, () => _pendingClick = () => _select(entry)));
        }

        public void ExecuteBack() => _pendingClick = _back;
        public void ExecuteCancel() => _pendingClick = _cancel;

        internal bool CanStepBack => _canGoBack;
        internal void StepBackOrCancel() => _pendingClick = _canGoBack ? _back : _cancel;

        // Process after native input and rechecking the selected formations, outside Gauntlet's event dispatch.
        internal void ApplyClick()
        {
            var click = _pendingClick;
            _pendingClick = null;
            click?.Invoke();
        }

        internal void Close()
        {
            _screen.UnregisterRadialMenuObject(this);
            _layer.InputRestrictions.ResetInputRestrictions();
            _layer.ReleaseMovie(_movie);
            _screen.RemoveLayer(_layer);
            foreach (var slot in Slots)
                slot.OnFinalize();
            OnFinalize();
        }
    }
}
