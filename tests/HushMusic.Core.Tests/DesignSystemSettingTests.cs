using HushMusic.Core.Abstractions;
using HushMusic.Core.Services;
using Xunit;

namespace HushMusic.Core.Tests;

public sealed class DesignSystemSettingTests
{
    [Theory]
    [InlineData("Hush", "Hush")]
    [InlineData("Windows", "Windows")]
    [InlineData("Liquid", "Liquid")]
    [InlineData("windows", "Windows")]
    [InlineData(" LIQUID ", "Liquid")]
    [InlineData("Hush Liquid", "Liquid")]
    [InlineData("hush", "Hush")]
    public void Normalizes_known_values_in_any_case(string setting, string expected) =>
        Assert.Equal(expected, DesignSystemSetting.Normalize(setting));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Fluent")]
    [InlineData("Aqua")]
    [InlineData("Liquid Glass")]
    public void Anything_unknown_is_Hush(string? setting) =>
        Assert.Equal(DesignSystemSetting.Hush, DesignSystemSetting.Normalize(setting));

    [Fact]
    public void Settings_lists_Hush_Windows_and_Hush_Liquid_in_that_order()
    {
        Assert.Equal(["Hush", "Windows", "Liquid"], DesignSystemSetting.All);
        Assert.Equal(["Hush", "Windows", "Hush Liquid"], DesignSystemSetting.All.Select(DesignSystemSetting.Label));
    }

    [Fact]
    public void Every_listed_value_normalizes_to_itself()
    {
        foreach (var design in DesignSystemSetting.All)
        {
            Assert.Equal(design, DesignSystemSetting.Normalize(design));
        }
    }

    [Fact]
    public void The_default_setting_is_Hush() =>
        Assert.Equal(DesignSystemSetting.Hush, DesignSystemSetting.Normalize(new AppSettings().DesignSystem));

    [Theory]
    [InlineData("Hush", null)]
    [InlineData("Windows", "Fluent")]
    [InlineData("Liquid", "Liquid")]
    [InlineData("unknown", null)]
    public void Each_design_has_its_own_override_folder(string setting, string? folder) =>
        Assert.Equal(folder, DesignSystemSetting.OverrideFolder(setting));

    [Theory]
    [InlineData("Hush", false)]
    [InlineData("Windows", true)]
    [InlineData("Liquid", false)]
    public void Only_the_Windows_design_gives_stock_controls_their_own_look(string setting, bool expected) =>
        Assert.Equal(expected, DesignSystemSetting.UsesStockControls(setting));

    [Theory]
    [InlineData("ms-appx:///Resources/Theme.xaml", "Liquid", "ms-appx:///Resources/Liquid/Theme.xaml")]
    [InlineData("ms-appx:///Resources/PageResources.xaml", "Fluent", "ms-appx:///Resources/Fluent/PageResources.xaml")]
    [InlineData("ms-appx:///resources/Styles.xaml", "Liquid", "ms-appx:///Resources/Liquid/Styles.xaml")]
    public void A_Hush_dictionary_maps_to_the_same_file_in_the_design_folder(string source, string folder, string expected) =>
        Assert.Equal(expected, DesignSystemSetting.OverrideSource(source, folder));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ms-appx:///Controls/PlayerBarResources.xaml")]
    [InlineData("ms-appx:///Resources/Liquid/Theme.xaml")]
    [InlineData("ms-appx:///Resources/Theme.json")]
    public void Other_dictionaries_have_no_override(string? source) =>
        Assert.Null(DesignSystemSetting.OverrideSource(source, "Liquid"));
}
