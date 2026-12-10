using Npgsql;
using Serviceloggen.Infrastructure.Persistence;

namespace Serviceloggen.IntegrationTests;

// Tester för PostgresUrl, som gör om driftmiljöns databasadress till en anslutningssträng för Npgsql.
// Testerna behöver ingen databas och hör inte till någon samling. De ligger i det här projektet
// eftersom enhetstestprojektet bara når Domain och Application, inte Infrastructure.
// Alla adresser och lösenord här är påhittade.
public class PostgresUrlTests
{
    // Hjälpmetod: gör om adressen och läser tillbaka delarna, så att testerna inte beror på
    // i vilken ordning Npgsql skriver dem i strängen.
    private static NpgsqlConnectionStringBuilder Parse(string url) => new(PostgresUrl.ToConnectionString(url));

    // En adress av den sort Render lämnar: utan port, med ett långt värdnamn.
    [Fact]
    public void ToConnectionString_UrlWithoutPort_UsesTheDefaultPort()
    {
        var parts = Parse("postgresql://serviceloggen:hemligt123@dpg-abc123-a/serviceloggen");

        Assert.Equal("dpg-abc123-a", parts.Host);
        Assert.Equal(5432, parts.Port);
        Assert.Equal("serviceloggen", parts.Database);
        Assert.Equal("serviceloggen", parts.Username);
        Assert.Equal("hemligt123", parts.Password);
    }

    // Porten i adressen används när den finns, och den korta stavningen "postgres://" fungerar också.
    [Theory]
    [InlineData("postgresql://anna:pw@db.example.test:6543/logg")]
    [InlineData("postgres://anna:pw@db.example.test:6543/logg")]
    public void ToConnectionString_UrlWithPort_UsesThatPort(string url)
    {
        var parts = Parse(url);

        Assert.Equal("db.example.test", parts.Host);
        Assert.Equal(6543, parts.Port);
        Assert.Equal("logg", parts.Database);
    }

    // Specialtecken i lösenordet skrivs som koder i en adress (%40 är @, %3A är kolon, %3B är semikolon, %2F är snedstreck).
    // De görs om till tecknen igen, och ett semikolon delar inte anslutningssträngen på fel ställe.
    [Fact]
    public void ToConnectionString_PasswordWithSpecialCharacters_IsDecodedAndKeptWhole()
    {
        var parts = Parse("postgresql://anna:p%40ss%3Aord%3Bx%2Fy@db/logg");

        Assert.Equal("p@ss:ord;x/y", parts.Password);
        Assert.Equal("anna", parts.Username);
        Assert.Equal("logg", parts.Database);
    }

    // Det som inte är en databasadress ger ett fel i stället för en halv anslutningssträng.
    [Theory]
    [InlineData("")]
    [InlineData("inte en adress")]
    [InlineData("Host=db;Database=logg;Username=anna;Password=pw")]
    [InlineData("https://anna:pw@db/logg")]
    [InlineData("postgresql://db/logg")]
    [InlineData("postgresql://anna@db/logg")]
    [InlineData("postgresql://anna:@db/logg")]
    [InlineData("postgresql://:pw@db/logg")]
    [InlineData("postgresql://anna:pw@db")]
    [InlineData("postgresql://anna:pw@db/")]
    public void ToConnectionString_InvalidUrl_ThrowsFormatException(string url)
    {
        Assert.Throws<FormatException>(() => PostgresUrl.ToConnectionString(url));
    }

    // Säkerhet: felmeddelandet hamnar i loggen, och får därför aldrig upprepa adressen eller lösenordet i den.
    [Theory]
    [InlineData("https://anna:superhemligt-losenord@db/logg")]
    [InlineData("postgresql://anna:superhemligt-losenord@db")]
    public void ToConnectionString_InvalidUrl_DoesNotRevealThePasswordInTheError(string url)
    {
        var error = Assert.Throws<FormatException>(() => PostgresUrl.ToConnectionString(url));

        Assert.DoesNotContain("superhemligt-losenord", error.Message);
        Assert.DoesNotContain("anna", error.Message);
    }
}
