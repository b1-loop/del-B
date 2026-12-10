using Npgsql;

namespace Serviceloggen.Infrastructure.Persistence;

// Gör om en databasadress skriven som en webbadress till den anslutningssträng som Npgsql vill ha.
// Driftmiljön (Render) lämnar adressen som "postgresql://användare:lösenord@värd:port/databas",
// medan Npgsql läser "Host=värd;Port=port;Database=databas;Username=användare;Password=lösenord".
// Klassen ligger i Infrastructure, eftersom det är det enda lagret som vet att databasen är PostgreSQL.
public static class PostgresUrl
{
    // Porten som PostgreSQL använder när adressen inte anger någon.
    private const int DefaultPort = 5432;

    // Samma text för alla fel. Den upprepar aldrig adressen, eftersom adressen innehåller lösenordet
    // och felmeddelanden hamnar i loggen.
    private const string InvalidUrl =
        "Databasadressen har fel format. Den ska se ut som postgresql://användare:lösenord@värd:port/databas.";

    // Gör om adressen. Kastar FormatException om den inte går att tolka.
    public static string ToConnectionString(string url)
    {
        // Uri är .NET:s klass för webbadresser. TryCreate delar upp adressen i sina delar
        // och svarar false i stället för att kasta ett fel om texten inte är en adress.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            throw new FormatException(InvalidUrl);
        }

        // Båda stavningarna förekommer. Något annat, som "https", är inte en databasadress.
        if (uri.Scheme is not ("postgresql" or "postgres"))
        {
            throw new FormatException(InvalidUrl);
        }

        // UserInfo är delen före @, alltså "användare:lösenord". Den delas vid det första kolonet.
        // Talet 2 betyder "högst två delar", så att ett kolon i lösenordet inte delar det en gång till.
        var userInfo = uri.UserInfo.Split(':', 2);

        // Sökvägen är "/databas". Snedstrecket tas bort.
        var database = uri.AbsolutePath.TrimStart('/');

        if (userInfo.Length != 2 || userInfo[0] == "" || userInfo[1] == "" || uri.Host == "" || database == "")
        {
            throw new FormatException(InvalidUrl);
        }

        // NpgsqlConnectionStringBuilder sätter ihop strängen åt oss och sköter specialtecken,
        // t.ex. ett semikolon i lösenordet, som annars hade delat strängen på fel ställe.
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            // Port är -1 när adressen inte anger någon port.
            Port = uri.Port == -1 ? DefaultPort : uri.Port,
            Database = Uri.UnescapeDataString(database),
            // I en adress skrivs specialtecken som koder, t.ex. %40 för @. UnescapeDataString gör om dem till tecknen igen.
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = Uri.UnescapeDataString(userInfo[1]),
        };

        return builder.ConnectionString;
    }
}
