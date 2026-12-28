namespace Waddamburo.App.Tests;

public sealed partial class SettingsMenuTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CategoriesKeepGreensAndTheModesOptions(bool home) => checkCategories(native: false, home);
}
