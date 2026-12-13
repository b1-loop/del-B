using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using Serviceloggen.Api.ErrorHandling;
using Serviceloggen.Api.Security;
using Serviceloggen.Application.Abstractions;
using Serviceloggen.Application.Auth;
using Serviceloggen.Application.Handovers;
using Serviceloggen.Application.Admin;
using Serviceloggen.Application.Issues;
using Serviceloggen.Application.Messages;
using Serviceloggen.Application.Metrics;
using Serviceloggen.Application.Patterns;
using Serviceloggen.Application.Workplaces;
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
// AddJsonOptions ställer in hur svaren görs om till JSON. JsonStringEnumConverter gör att enum-värden
// skickas som text ("Ship") i stället för som siffra (0). Text går att läsa i appen,
// och svaren ändras inte om någon byter ordning på värdena i en enum.
builder.Services
    .AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    // Bestämmer svaret när ett anrop inte går att läsa (trasig JSON, fel datatyp, tom kropp).
    // Utan den här raden svarar ASP.NET på engelska och skriver ut namn på interna klasser. Se InvalidRequestResponse.
    .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = InvalidRequestResponse.Create);

// Hämtar anslutningssträngen till databasen från inställningarna (user secrets lokalt, miljövariabler i drift).
// Den innehåller lösenordet och får därför aldrig stå i koden eller i appsettings.json.
// "??" betyder "om värdet saknas": då vägrar appen starta och säger varför,
// i stället för att krascha senare vid första anropet mot databasen.
var connectionString = builder.Configuration.GetConnectionString("Default");

// I drift (Render) kommer adressen i stället i miljövariabeln DATABASE_URL, skriven som en webbadress:
// postgresql://användare:lösenord@värd/databas. PostgresUrl gör om den till formatet ovan.
// Finns båda gäller ConnectionStrings:Default, så att den lokala uppsättningen aldrig ändras av misstag.
// En tom text räknas som att inställningen saknas.
if (string.IsNullOrWhiteSpace(connectionString) && builder.Configuration["DATABASE_URL"] is { Length: > 0 } databaseUrl)
{
    connectionString = PostgresUrl.ToConnectionString(databaseUrl);
}

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Anslutningen till databasen saknas. Sätt 'ConnectionStrings:Default' med user secrets lokalt, eller miljövariabeln DATABASE_URL i drift.");
}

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
builder.Services.AddScoped<WorkplaceAccess>();
builder.Services.AddScoped<IssueService>();
builder.Services.AddScoped<WorkplaceService>();
builder.Services.AddScoped<HandoverService>();
builder.Services.AddScoped<PatternService>();
builder.Services.AddScoped<MetricsService>();
builder.Services.AddScoped<PassengerMessageService>();
builder.Services.AddScoped<AdminDepartureService>();
builder.Services.AddScoped<AdminUserService>();

// Validatorn för formuläret "Logga problem". Den som ber om kontraktet IValidator<LogIssueRequest>
// får vår LogIssueRequestValidator. Vi har en enda validator, så den registreras för hand här
// i stället för med ett tilläggspaket som letar upp alla validatorer automatiskt.
builder.Services.AddScoped<IValidator<LogIssueRequest>, LogIssueRequestValidator>();

// Validatorn för formuläret "Rätta problem" (US-1.8). Den registreras på samma sätt.
builder.Services.AddScoped<IValidator<CorrectIssueRequest>, CorrectIssueRequestValidator>();

// Autentisering: talar om hur API:t tar reda på vem som anropar. "JwtBearer" betyder att token
// skickas i rubriken "Authorization: Bearer <token>" i varje anrop.
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // Behåller namnen på uppgifterna som de står i token ("role", "sub").
        // Annars byter ASP.NET ut dem mot långa äldre namn, och TokenClaims hade inte stämt.
        options.MapInboundClaims = false;

        // Reglerna som en token måste klara för att godkännas. Samma inställningar
        // som JwtTokenService använde när den skapade token.
        options.TokenValidationParameters = new TokenValidationParameters
        {
            // Signaturen måste stämma med vår hemliga nyckel. Stoppar ändrade och påhittade token (MB-1).
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(jwtSettings.GetKeyBytes()),

            // Token måste vara utgiven av vårt API och avsedd för vår app.
            ValidateIssuer = true,
            ValidIssuer = jwtSettings.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtSettings.Audience,

            // Token får inte ha gått ut. ClockSkew är hur mycket klockorna får gå fel.
            // Standardvärdet är fem minuter. Vi har bara en server, så en halv minut räcker.
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),

            // Talar om vilka uppgifter som är användarens namn och roll, så att t.ex. [Authorize(Roles = ...)] fungerar.
            NameClaimType = TokenClaims.Name,
            RoleClaimType = TokenClaims.Role,
        };
    });

// Auktorisering: reglerna för vad en inloggad användare får göra.
// FallbackPolicy gäller alla endpoints som inte säger något annat: de kräver inloggning.
// En endpoint som någon glömmer att märka blir därmed låst, inte öppen.
// Undantagen märks med [AllowAnonymous].
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

// Central felhantering. AddProblemDetails slår på formatet ProblemDetails för felsvar,
// och AddExceptionHandler talar om vilken klass som ska ta hand om undantag.
builder.Services.AddProblemDetails();

// Taket för inloggningsförsök per avsändare. Reglerna står i LoginRateLimit.
builder.Services.AddRateLimiter(options =>
{
    LoginRateLimit.Configure(options, builder.Configuration);
    PublicPageRateLimit.AddPolicy(options, builder.Configuration);
});
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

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

// Säkerhetsrubriker på alla svar från API:t. "app.Use" lägger till en egen länk i kedjan.
// OnStarting körs precis innan svaret börjar skickas, så rubrikerna kommer med även på felsvar
// och kan inte tas bort av något längre ner i kedjan.
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        // Spara inte svaret. Listor med problem ska inte ligga kvar i webbläsarens cache på en delad dator.
        context.Response.Headers.CacheControl = "no-store";

        // Gissa inte innehållstyp. Lita på den typ som API:t anger.
        context.Response.Headers.XContentTypeOptions = "nosniff";

        return Task.CompletedTask;
    });

    // Lämnar över till nästa länk i kedjan.
    await next();
});

// Felhanteringen ligger först, eftersom den bara kan fånga fel från det som kommer efter den i kedjan.
// Kastas ett undantag längre ner lämnas det till ApiExceptionHandler.
app.UseExceptionHandler();

// Stoppar anrop som inte kommer genom appens webbserver (nginx), om en delad nyckel är inställd. Se ProxyKeyMiddleware.
// Den ligger före inloggningen: ett anrop som går förbi nginx når aldrig fram till den.
app.UseMiddleware<ProxyKeyMiddleware>();

// Slår på begränsaren. Den gäller bara endpoints som pekar ut en regel med [EnableRateLimiting], alltså inloggningen.
// Den ligger efter nyckelkontrollen, eftersom den litar på adressen som bara vår nginx får skicka.
app.UseRateLimiter();

// Skickar anrop som kommer via http vidare till https, så att trafiken är krypterad.
app.UseHttpsRedirection();

// Autentisering: läser token i anropet, kontrollerar den och fyller i vem användaren är.
// Ett anrop utan token stoppas inte här. Det går vidare som "inte inloggad".
app.UseAuthentication();

// Auktorisering: avgör om användaren får nå endpointen. Måste ligga efter UseAuthentication,
// eftersom den behöver veta vem användaren är. Här blir det 401 om token saknas eller är ogiltig.
app.UseAuthorization();

// Kopplar varje adress (t.ex. /api/issues) till rätt metod i rätt controller.
app.MapControllers();

// Startar webbservern och väntar på anrop tills programmet stängs av.
app.Run();
