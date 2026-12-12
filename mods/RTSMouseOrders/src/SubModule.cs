using HarmonyLib;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace RTSMouseOrders
{
    public sealed class SubModule : MBSubModuleBase
    {
        private readonly Harmony _harmony = new Harmony("local.rtsmouseorders");
        private bool _active;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            Activate();
        }

        public override void OnSubModuleActivated() => Activate();
        public override void OnSubModuleDeactivated() => Deactivate();

        private void Activate()
        {
            if (_active) return;
            try
            {
                _harmony.PatchAll(typeof(SubModule).Assembly);
                _active = true;
            }
            catch
            {
                _harmony.UnpatchAll(_harmony.Id);
                throw;
            }
            Debug.Print("[RTSMouseOrders] Mouse order wheel patches attached.");
        }

        private void Deactivate()
        {
            if (!_active) return;
            OrderInputPatch.Deactivate();
            _harmony.UnpatchAll(_harmony.Id);
            _active = false;
        }

        protected override void OnSubModuleUnloaded()
        {
            Deactivate();
            base.OnSubModuleUnloaded();
        }
    }
}
