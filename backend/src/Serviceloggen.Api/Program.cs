// Program.cs är startpunkten för API:t. Filen gör två saker i tur och ordning:
// 1. Registrerar de tjänster som appen behöver (allt före builder.Build()).
// 2. Bestämmer vad som händer med varje HTTP-anrop (allt efter builder.Build()).

// Skapar en "byggare" som läser in inställningar (appsettings.json, miljövariabler)
// och samlar ihop tjänsterna innan appen startas.
var builder = WebApplication.CreateBuilder(args);

// Talar om att vi använder controllers, alltså klasser där varje metod svarar på en endpoint.
builder.Services.AddControllers();

// Bygger den färdiga appen. Efter den här raden går det inte att registrera fler tjänster.
var app = builder.Build();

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
