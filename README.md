# Serviceloggen – Del B: bygg och leverera

> **Fiktivt case** inspirerat av Stena Line och byggt på offentlig information. Företaget har inte beställt något. Alla personer, fartyg och all data är påhittade. Ingen logotyp används, och inga av företagets riktiga system har testats.

Serviceloggen är en mobilanpassad webbapp där personalen loggar service- och komfortproblem på sitt fartyg eller i sin terminal, och där skiftledaren stänger problem och lämnar över de öppna till nästa skift.

| | |
|---|---|
| **Del A – analys, design och plan** | https://github.com/b1-loop/del-A |
| **Klickbar prototyp (Del A)** | https://b1-loop.github.io/del-A/docs/05-design/ |
| **GitHub Project** | https://github.com/users/b1-loop/projects/15 |
| **Driftsatt app** | https://serviceloggen-web.onrender.com |
| **Testkonton** | [Se nedan](#testkonton) |
| **Säkerhetsgenomgång** | [`docs/sakerhet`](docs/sakerhet/README.md) |
| **Beslut och avvikelser från Del A** | [`docs/beslut.md`](docs/beslut.md) |
| **AI-logg** | [`docs/ai-logg.md`](docs/ai-logg.md) |

## Driftsatt app
Appen körs hos [Render](https://render.com) på gratisnivån: https://serviceloggen-web.onrender.com

- **Första sidan kan ta ungefär en minut.** En tjänst på gratisnivån somnar efter 15 minuter utan trafik och startas igen vid nästa besök. Det gäller både appen och API:t, så även den första inloggningen kan dröja.
- **Databasen innehåller bara påhittad testdata** och fylls automatiskt när den är tom.
- **Driftsättningen sköts av GitHub Actions.** En ändring som mergas till `main` och klarar testerna går ut av sig själv (beslut 61).
- **API:t tar bara emot anrop genom appen.** Det har en egen adress hos Render, men den svarar 403 på allt utom hälsokontrollen. Skälet står i [säkerhetsgenomgången](docs/sakerhet/README.md).
- Driftmiljön beskrivs i [`render.yaml`](render.yaml): en PostgreSQL-databas, API:t och frontend. Inga hemligheter står i repot. De skapas eller skrivs in hos Render (beslut 60 i [`docs/beslut.md`](docs/beslut.md)).

## Testkonton
Alla konton är påhittade och har samma testlösenord: **`Fyrtorn-Test-2026`**

Logga in med anställningsnumret och lösenordet på https://serviceloggen-web.onrender.com.

| Anställningsnummer | Namn | Roll | Arbetsplats | Får göra |
|---|---|---|---|---|
| `1001` | Ida | Personal | M/S Nordvåg (fartyg) | Se, logga och kommentera problem på fartyget, och söka i dess arkiv |
| `1002` | Anton | Skiftledare | M/S Nordvåg (fartyg) | Samma som personal, och dessutom stänga problem, lämna över skiftet och kvittera en överlämning |
| `1003` | Maja | Skiftledare | M/S Nordvåg (fartyg) | Samma som Anton. Två skiftledare behövs för att visa en överlämning: en lämnar över, den andra kvitterar. |
| `2001` | Omar | Personal | Terminal Göteborg | Samma som Ida, men i terminalen |
| `2002` | Elsa | Skiftledare | Terminal Göteborg | Samma som Anton, men i terminalen |
| `2003` | Johan | Skiftledare | Terminal Göteborg | Samma som Elsa |
| `3001` | Sara | Ruttansvarig | Ingen, ansvarar för rutten Göteborg–Frederikshavn | Se problemen på ruttens båda arbetsplatser, mönster och mätvärden. Får inte logga, kommentera eller stänga. |
| `9001` | Admin | Admin | Ingen | Logga in. Rollen ser inga problem, och det finns ingen adminvy i den här versionen. |

Bra att veta när du provar:

- **Varje roll ser bara sitt eget.** Ida ser fartyget och inte terminalen. Allt annat nekas av API:t, inte bara av appen.
- **Fem felaktiga lösenord i rad låser kontot i 15 minuter.** Svaret ser ut som vid fel lösenord, så att det inte går att se att kontot är låst.
- **Högst 20 inloggningsförsök per minut från samma adress.** Därefter svarar appen "För många inloggningsförsök" tills minuten har gått.
- Lösenordet är påhittat och skyddar bara testdata. Det sätts som en miljövariabel när databasen fylls och står inte i koden.

## Mätvärden
Del A:s tekniska plan har två mätvärden som ska visa om lösningen hjälper. De räknas fram ur databasen av API:t (`GET /api/routes/{id}/metrics`) och visas för den ruttansvariga längst ner på sidan Mönster.

Avläst från den driftsatta appen den 11 december 2026, för rutten Göteborg–Frederikshavn:

| Mätvärde | Resultat | Mål i Del A |
|---|---|---|
| **1. Andel återkommande problem per månad** | oktober 50 % (3 av 6), november 25 % (1 av 4), december 14 % (1 av 7) | Ska minska över tid |
| **2. Andel överlämningar som kvitteras inom 30 minuter** | 75 % (6 av 8) | Minst 90 % |

Utöver månaderna i tabellen finns januari med 0 % (0 av 1): ett enda problem, som inte var återkommande.

**Det här visar siffrorna inte.** All data är påhittad testdata som läggs in när databasen skapas. Siffrorna visar att mätningen fungerar på riktigt, mot den driftsatta databasen och med testade regler. De visar inte att lösningen hjälper. Att andelen återkommande sjunker och att överlämningarna hamnar under målet är valt i testdatan, inte uppmätt i en verksamhet. Datumen i testdatan räknas från dagen databasen fylls, så månaderna flyttar sig om databasen skapas om en annan dag.

**Så räknas de** (beslut 62 i [`docs/beslut.md`](docs/beslut.md)):

- Ett problem räknas till den månad det loggades, i svensk tid. En månad utan problem visas inte alls.
- En överlämning är i tid om den kvitterades inom 30 minuter. Exakt 30 minuter räknas som i tid.
- En överlämning som aldrig kvitteras räknas som för sen när 30 minuter har gått. Annars hade andelen kunnat bli 100 % av att ingen läser.
- Finns det inget att räkna på visas ingen andel. "0 av 0" är inte samma sak som 0 %.
- Bara den som är ansvarig för rutten får se värdena. Alla andra får 403.

Vill du se dem själv: logga in som ruttansvarig och öppna Mönster från startsidan.

## Teknik
| Del | Val |
|---|---|
| Backend | .NET 10 Web API, Clean Architecture |
| Databas | PostgreSQL med Entity Framework Core |
| Frontend | React + TypeScript |
| Drift | Docker, Render och GitHub Actions |

## Köra lokalt
Det finns två sätt. Det första kräver bara Docker och är det enklaste om du bara vill se appen.

### 1. Hela appen i Docker
Kräver [Docker Desktop](https://www.docker.com/products/docker-desktop/).

```powershell
# Skapa filen med lokala inställningar. Den checkas aldrig in.
Copy-Item .env.example .env

# Bygg och starta databasen, API:t och frontend.
docker compose up -d --build
```

Öppna http://localhost:8080 och logga in med ett av [testkontona](#testkonton). Lösenordet är det som står som `SEED_TEST_PASSWORD` i din `.env`. Har du inte ändrat filen är det `byt-mig`.

Databasen skapas och fylls med påhittad testdata första gången. Byt gärna värdena i `.env` mot egna, se kommentarerna i filen.

```powershell
# Stäng av. Datan finns kvar till nästa gång.
docker compose down

# Stäng av och ta bort databasen, om du vill börja om från en tom.
docker compose down -v
```

### 2. Utvecklingsläge
Kräver [.NET SDK 10](https://dotnet.microsoft.com/download), [Node 24](https://nodejs.org) och Docker Desktop. Databasen körs i Docker, API:t och frontend direkt på datorn.

```powershell
# 1. Starta bara databasen. Den lyssnar på port 5433.
Copy-Item .env.example .env
docker compose up -d db

# 2. Ge API:t sina hemligheter. De sparas utanför repot (user secrets).
#    Lösenordet i anslutningssträngen ska vara samma som POSTGRES_PASSWORD i .env.
cd backend/src/Serviceloggen.Api
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5433;Database=serviceloggen;Username=serviceloggen;Password=byt-mig"
dotnet user-secrets set "Jwt:Key" "en-egen-slumpad-nyckel-pa-minst-32-tecken"
dotnet user-secrets set "Seed:TestPassword" "ett-eget-testlosenord"

# 3. Starta API:t. Det kör migreringarna och fyller en tom databas. Det lyssnar på http://localhost:5205.
dotnet run
```

I ett annat fönster:

```powershell
# 4. Starta frontend. Den lyssnar på http://localhost:5173 och skickar /api vidare till API:t.
cd frontend
npm install
npm run dev
```

Öppna http://localhost:5173 och logga in med ett testkonto och lösenordet du satte som `Seed:TestPassword`.

### Köra testerna
```powershell
# Backend: enhetstester och integrationstester. Integrationstesterna startar en egen
# PostgreSQL i Docker (Testcontainers), så Docker Desktop måste vara igång.
dotnet test backend/Serviceloggen.sln

# Frontend
cd frontend
npm test
npm run lint
```

Samma tester körs av GitHub Actions på varje pull request, se [`.github/workflows/ci.yml`](.github/workflows/ci.yml).

## AI
AI har använts i arbetet. Vad AI gjorde och vad jag själv tog ställning till står i [AI-loggen](docs/ai-logg.md). Instruktionerna som styr AI:n finns i [CLAUDE.md](CLAUDE.md).
