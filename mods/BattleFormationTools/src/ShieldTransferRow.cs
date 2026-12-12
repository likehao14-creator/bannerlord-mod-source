using System.Collections.Generic;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;

namespace BattleFormationTools
{
    [PrefabExtension("OrderTransferPopup", "descendant::NavigationScopeTargeter[@ScopeID='TransferSliderScope']")]
    internal sealed class ShieldTransferRow : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Prepend;

        [PrefabExtensionText]
        public string Row => @"
<ListPanel IsVisible=""@ShieldTransferVisible"" WidthSizePolicy=""CoverChildren"" HeightSizePolicy=""Fixed"" SuggestedHeight=""38"" MarginTop=""8"" HorizontalAlignment=""Center"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
  <Children>
    <ButtonWidget Id=""ShieldTransferFilter"" Command.Click=""ExecuteShieldTransferFilter"" WidthSizePolicy=""Fixed"" HeightSizePolicy=""Fixed"" SuggestedWidth=""164"" SuggestedHeight=""38"" VerticalAlignment=""Center"" Brush=""ButtonBrush2"" UpdateChildrenStates=""true"" DoNotPassEventsToChildren=""true"">
      <Children>
        <TextWidget DoNotAcceptEvents=""true"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Brush=""Popup.Button.Text"" Brush.FontSize=""20"" Text=""@ShieldTransferButton"" />
      </Children>
    </ButtonWidget>
    <TextWidget DoNotAcceptEvents=""true"" WidthSizePolicy=""Fixed"" HeightSizePolicy=""Fixed"" SuggestedWidth=""530"" SuggestedHeight=""38"" MarginLeft=""12"" VerticalAlignment=""Center"" Brush=""Order.TransferPopup.TitleText"" Brush.FontSize=""19"" Text=""@ShieldTransferSummary"" />
  </Children>
</ListPanel>";
    }

    [PrefabExtension("OrderTransferPopup", "descendant::SliderWidget[@Id='TransferSlider']")]
    internal sealed class ShieldTransferSlider : PrefabExtensionSetAttributePatch
    {
        public override List<Attribute> Attributes => new List<Attribute> { new Attribute("MarginTop", "14") };
    }
}
