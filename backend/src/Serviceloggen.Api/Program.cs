using Serviceloggen.Application.Auth;
using Serviceloggen.Infrastructure;
using Serviceloggen.Infrastructure.Persistence;
using Serviceloggen.Infrastructure.Security;

// Program.cs är startpunkten för API:t. Filen gör två saker i tur och ordning:
// 1. Registrerar de tjänster som appen behöver (allt före builder.Build()).
// 2. Bestämmer vad som händer med varje HTTP-anrop (allt efter builder.Build()).

// Skapar en "byggare" som läser in inställningar (appsettings.json, miljövariabler)
// och samlar ihop tjänsterna innan appen startas.
var builder = WebApplication.CreateBuilder(args);

// Talar om att vi använder controllers, alltså klasser där varje metod svarar på en endpoint.
builder.Services.AddControllers();

// Hämtar anslutningssträngen till databasen från inställningarna (user secrets lokalt, miljövariabler i drift).
// Den innehåller lösenordet och får därför aldrig stå i koden eller i appsettings.json.
// "??" betyder "om värdet saknas": då vägrar appen starta och säger varför,
// i stället för att krascha senare vid första anropet mot databasen.
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException(
        "Anslutningssträngen 'ConnectionStrings:Default' saknas. Sätt den med user secrets lokalt eller som miljövariabel i drift.");

// Läser avsnittet "Jwt" ur inställningarna och fyller ett JwtSettings-objekt med värdena.
// Get<JwtSettings>() matchar namnen: "Jwt:Issuer" hamnar i egenskapen Issuer och så vidare.
// Nyckeln (Jwt:Key) kommer från user secrets eller en miljövariabel, resten från appsettings.json.
var jwtSettings = builder.Configuration.GetSection("Jwt").Get<JwtSettings>() ?? new JwtSettings();

// Vägrar starta om nyckeln saknas eller är för kort, av samma skäl som med anslutningssträngen.
jwtSettings.EnsureValid();

// Registrerar databasen och övriga tjänster från Infrastructure för dependency injection.
builder.Services.AddInfrastructure(connectionString, jwtSettings);

// Registrerar användningsfallen från Application. Scoped, alltså en per HTTP-anrop,
// eftersom LoginService använder IUserRepository som också är scoped.
builder.Services.AddScoped<LoginService>();

// Bygger den färdiga appen. Efter den här raden går det inte att registrera fler tjänster.
var app = builder.Build();

// Gör databasen redo innan appen börjar ta emot anrop, om inställningen är påslagen.
// Den står i appsettings.json. Tester som saknar databas stänger av den.
if (app.Configuration.GetValue<bool>("Database:InitializeOnStartup"))
{
    // Lösenordet för testkontona läses från inställningarna (user secrets lokalt, miljövariabel i drift),
    // så att det aldrig står i koden.
    var testPassword = app.Configuration["Seed:TestPassword"]
        ?? throw new InvalidOperationException(
            "Inställningen 'Seed:TestPassword' saknas. Sätt den med user secrets lokalt eller som miljövariabel i drift.");

    // Kör migreringar som saknas och fyller en tom databas med testdata.
    await app.Services.InitializeDatabaseAsync(testPassword);
}

// Härifrån beskrivs kedjan som varje anrop passerar, uppifrån och ner (middleware).

// Skickar anrop som kommer via http vidare till https, så att trafiken är krypterad.
app.UseHttpsRedirection();

// Kontrollerar om den som anropar har rätt att nå endpointen.
// Gör ingen nytta förrän vi har lagt till inloggning, men platsen i kedjan är viktig.
app.UseAuthorization();

// Kopplar varje adress (t.ex. /api/issues) till rätt metod i rätt controller.
app.MapControllers();

// Startar webbservern och väntar på anrop tills programmet stängs av.
app.Run();
