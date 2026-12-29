using Portfolio.Api;
using Portfolio.Domain;

namespace Portfolio.Tests;

public class DomainTests
{
    [Fact]
    public void Chosen_projects_never_open_the_whole_organisation()
    {
        // Even when the list is empty or the row says private.
        var scope = AccessScope.From([new() { OrganisationId = 1 }, new() { OrganisationId = 2, IncludePrivate = true }, new() { OrganisationId = 3, SelectedOnly = true, IncludePrivate = true },
            new() { OrganisationId = 4, SelectedOnly = true, Projects = { new() { OrganisationId = 4, ProjectId = 40 } } }]);
        Assert.Equal([1, 2, 3, 4], scope.Organisations);
        Assert.Equal([1, 2], scope.Whole);
        Assert.Equal([2], scope.WithPrivate);
        Assert.Equal([3, 4], scope.Selected);
        Assert.Equal([40], scope.Projects);
    }

    [Fact]
    public void Setting_uses_organisation_then_global_then_default()
    {
        var definition = SettingCatalogue.Find(SettingCatalogue.StaleCriticalMonths)!;
        Setting global = new() { Key = definition.Key, Value = "9" }, own = new() { Key = definition.Key, OrganisationId = 1, Value = "12" };
        Assert.Equal("7", SettingCatalogue.Resolve(definition, [], 1));
        Assert.Equal("9", SettingCatalogue.Resolve(definition, [global, own], 2));
        Assert.Equal("12", SettingCatalogue.Resolve(definition, [global, own], 1));
        Assert.Equal("9", SettingCatalogue.Resolve(definition, [global, own], null));
    }

    [Theory]
    [InlineData(SettingCatalogue.StaleWarningMonths, "0", false)]
    [InlineData(SettingCatalogue.StaleWarningMonths, "5.5", false)]
    [InlineData(SettingCatalogue.StaleWarningMonths, "6", true)]
    [InlineData(SettingCatalogue.TimeZone, "Europe/Amsterdam", true)]
    [InlineData(SettingCatalogue.TimeZone, "Mars/Base", false)]
    [InlineData(SettingCatalogue.DailySyncTime, "23:59", true)]
    [InlineData(SettingCatalogue.DailySyncTime, "24:00", false)]
    public void Setting_values_are_checked(string key, string value, bool valid) => Assert.Equal(valid, SettingCatalogue.Find(key)!.Validate(value) is null);

    [Fact]
    public void Built_in_defaults_are_valid() => Assert.All(SettingCatalogue.All, d => Assert.Null(d.Validate(d.Default)));

    [Theory]
    [InlineData("http://localhost:5080", true)]
    [InlineData("https://portfolio.example.org", true)]
    [InlineData("http://portfolio.example.org", false)]
    [InlineData("https://example.org/path", false)]
    [InlineData("", false)]
    public void Public_address_must_be_secure(string url, bool valid) =>
        Assert.Equal(valid, Record.Exception(() => new AppOptions { PublicUrl = url }.ParsePublicUrl()) is null);
}
