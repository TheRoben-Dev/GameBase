using App.Core.Platform;

namespace App.Tests.Unit;

public class SecretNamesTests
{
    [Theory]
    [InlineData("steam.webApiKey")]
    [InlineData("steam.steamId")]
    [InlineData("self-test")]
    [InlineData("a")]
    [InlineData("epic_token.2")]
    public void Names_made_of_letters_digits_dots_dashes_and_underscores_are_taken(string name) => Assert.True(SecretNames.IsValid(name));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData(".hidden")]
    [InlineData("ends.")]
    [InlineData("two..dots")]
    [InlineData("../escape")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("c:x")]
    [InlineData("with space")]
    [InlineData("nul\0")]
    [InlineData("ümlaut")]
    [InlineData("-dash")]
    public void Anything_that_could_leave_the_folder_or_is_no_file_name_is_refused(string? name)
    {
        Assert.False(SecretNames.IsValid(name));
        if (name is not null) Assert.Throws<ArgumentException>(() => SecretNames.Checked(name));
    }

    [Fact]
    public void A_name_longer_than_the_limit_is_refused()
    {
        Assert.True(SecretNames.IsValid(new string('a', SecretNames.MaxLength)));
        Assert.False(SecretNames.IsValid(new string('a', SecretNames.MaxLength + 1)));
    }
}
