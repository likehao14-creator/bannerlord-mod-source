using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;
using MCM.Common;

namespace PlayerShieldCleave
{
    public sealed class CleaveSettings : AttributeGlobalSettings<CleaveSettings>
    {
        public override string Id => "PlayerShieldCleave";
        public override string DisplayName => "突破格挡";
        public override string FolderName => "PlayerShieldCleave";
        public override string FormatType => "json";

        [SettingPropertyBool("启用突破格挡", RequireRestart = false, Order = 0,
            HintText = "近战挥砍突破敌人的武器格挡、正盾与背盾，按普通身体命中结算伤害。")]
        [SettingPropertyGroup("突破格挡", GroupOrder = 0)]
        public bool GuardBreakEnabled { get; set; } = true;

        [SettingPropertyDropdown("适用范围", RequireRestart = false, Order = 1)]
        [SettingPropertyGroup("突破格挡", GroupOrder = 0)]
        public Dropdown<string> GuardBreakScope { get; set; } = NewScope();

        [SettingPropertyFloatingInteger("触发概率 (%)", 0f, 100f, "0.00", RequireRestart = false, Order = 2)]
        [SettingPropertyGroup("突破格挡", GroupOrder = 0)]
        public float GuardBreakChance { get; set; } = 100f;

        [SettingPropertyBool("启用群体攻击", RequireRestart = false, Order = 0,
            HintText = "同一刀可以继续命中刀锋实际扫到的其他敌人。")]
        [SettingPropertyGroup("群体攻击", GroupOrder = 1)]
        public bool CleaveEnabled { get; set; } = true;

        [SettingPropertyDropdown("适用范围", RequireRestart = false, Order = 1)]
        [SettingPropertyGroup("群体攻击", GroupOrder = 1)]
        public Dropdown<string> CleaveScope { get; set; } = NewScope();

        [SettingPropertyFloatingInteger("触发概率 (%)", 0f, 100f, "0.00", RequireRestart = false, Order = 2)]
        [SettingPropertyGroup("群体攻击", GroupOrder = 1)]
        public float CleaveChance { get; set; } = 100f;

        [SettingPropertyBool("穿透友军", RequireRestart = false, Order = 3,
            HintText = "挥砍可以穿过友军，继续攻击刀锋范围内的目标，友军不会因此受伤。")]
        [SettingPropertyGroup("群体攻击", GroupOrder = 1)]
        public bool PassThroughAllies { get; set; } = true;

        [SettingPropertyBool("启用避免打断", RequireRestart = false, Order = 0,
            HintText = "普通非致命命中不会打出硬直，仍会掉血；摔伤、骑冲、踢踹与盾击按游戏原有规则处理。")]
        [SettingPropertyGroup("避免打断", GroupOrder = 2)]
        public bool NoStaggerEnabled { get; set; } = true;

        [SettingPropertyDropdown("适用范围", RequireRestart = false, Order = 1)]
        [SettingPropertyGroup("避免打断", GroupOrder = 2)]
        public Dropdown<string> NoStaggerScope { get; set; } = NewScope();

        [SettingPropertyFloatingInteger("触发概率 (%)", 0f, 100f, "0.00", RequireRestart = false, Order = 2)]
        [SettingPropertyGroup("避免打断", GroupOrder = 2)]
        public float NoStaggerChance { get; set; } = 100f;

        private static Dropdown<string> NewScope() => new Dropdown<string>(new[] { "仅玩家", "玩家及家族英雄" }, 0);
    }
}
