using System;
using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;

namespace BattleFormationTools
{
    public sealed class FormationPresetSettings : AttributeGlobalSettings<FormationPresetSettings>
    {
        public override string Id => "BattleFormationTools_FormationPresets";
        public override string DisplayName => "战场编组";
        public override string FolderName => "BattleFormationTools";
        public override string FormatType => "json";

        [SettingPropertyBool("启用战中自动换队", RequireRestart = false, Order = 0,
            HintText = "下一场野战起生效。只处理主队内已设编组预设的兵种；手动调过的士兵和使用 SAE 驻点的队伍不自动换队。")]
        [SettingPropertyGroup("战中自动换队", GroupOrder = 0)]
        public bool AutoReassignment { get; set; }

        [SettingPropertyInteger("失去坐骑时调入", 0, 8, "0", RequireRestart = false, Order = 1,
            HintText = "0 为关闭；1–8 为原版队号。")]
        [SettingPropertyGroup("战中自动换队")]
        public int DismountedFormation { get; set; }

        [SettingPropertyInteger("重新骑乘时调入", 0, 8, "0", RequireRestart = false, Order = 2,
            HintText = "0 为关闭；1–8 为原版队号。")]
        [SettingPropertyGroup("战中自动换队")]
        public int MountedFormation { get; set; }

        [SettingPropertyInteger("弓弩投石弹药耗尽时调入", 0, 8, "0", RequireRestart = false, Order = 3,
            HintText = "0 为关闭；1–8 为原版队号。")]
        [SettingPropertyGroup("战中自动换队")]
        public int OutOfAmmoFormation { get; set; }
    }

    internal sealed class FormationPresetAutoOptions
    {
        private FormationPresetAutoOptions(int dismounted, int mounted, int outOfAmmo)
        {
            DismountedSlot = ToSlot(dismounted);
            MountedSlot = ToSlot(mounted);
            OutOfAmmoSlot = ToSlot(outOfAmmo);
        }

        internal int DismountedSlot { get; }
        internal int MountedSlot { get; }
        internal int OutOfAmmoSlot { get; }

        internal static FormationPresetAutoOptions Read() => FromSettings(FormationPresetSettings.Instance);

        internal static FormationPresetAutoOptions FromSettings(FormationPresetSettings settings) =>
            settings == null || !settings.AutoReassignment ||
            (settings.DismountedFormation == 0 && settings.MountedFormation == 0 && settings.OutOfAmmoFormation == 0)
                ? null
                : new FormationPresetAutoOptions(settings.DismountedFormation, settings.MountedFormation, settings.OutOfAmmoFormation);

        private static int ToSlot(int formation)
        {
            if (formation < 0 || formation > 8) throw new ArgumentOutOfRangeException(nameof(formation));
            return formation - 1;
        }
    }
}