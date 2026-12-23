using Content.Shared._WG.CCVar;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    /// <summary>Robust uses one colour for all tab titles. Keep the native pages and use a wrapping button strip.</summary>
    private void RefreshCreatorTabs()
    {
        var adult = WolfgateCVars.AllowsAnatomy(_cfgManager);
        var index = GenitalsTab.GetPositionInParent();
        if (!adult && TabContainer.CurrentTab == index)
            TabContainer.CurrentTab = 0;

        TabContainer.SetTabVisible(index, adult);
        TabContainer.TabsVisible = !adult;
        CreatorTabStrip.Visible = adult;
        CreatorTabStrip.RemoveAllChildren();
        if (!adult)
            return;

        var group = new ButtonGroup();
        for (var i = 0; i < TabContainer.ChildCount; i++)
        {
            if (!TabContainer.GetTabVisible(i))
                continue;

            var page = i;
            var button = new Button
            {
                Name = i == index ? "NsfwTabButton" : $"CreatorPage{i}",
                Text = TabContainer.GetActualTabTitle(i),
                ToggleMode = true,
                Group = group,
                Pressed = TabContainer.CurrentTab == i,
                StyleClasses = { "CreatorToggle" },
            };
            if (i == index)
                button.Modulate = Color.FromHex("#FF93B9");

            button.OnPressed += _ => TabContainer.CurrentTab = page;
            CreatorTabStrip.AddChild(button);
        }
    }

    private void OnCreatorTabChanged(int index)
    {
        if (CreatorTabStrip.Visible && index < CreatorTabStrip.ChildCount)
            ((Button) CreatorTabStrip.GetChild(index)).Pressed = true;
    }

    private void OnAdultFlag(bool value)
    {
        RefreshCreatorTabs();
        UpdateInnateOrgans();
    }

    private void WatchAdultFlags()
    {
        _cfgManager.OnValueChanged(WolfgateCVars.IntimacyNsfwEnabled, OnAdultFlag);
        _cfgManager.OnValueChanged(WolfgateCVars.AnatomyEnabled, OnAdultFlag);
        _cfgManager.OnValueChanged(WolfgateCVars.IntimacyEnabled, OnAdultFlag);
        RefreshCreatorTabs();
    }

    private void UnwatchAdultFlags()
    {
        _cfgManager.UnsubValueChanged(WolfgateCVars.IntimacyNsfwEnabled, OnAdultFlag);
        _cfgManager.UnsubValueChanged(WolfgateCVars.AnatomyEnabled, OnAdultFlag);
        _cfgManager.UnsubValueChanged(WolfgateCVars.IntimacyEnabled, OnAdultFlag);
    }
}
