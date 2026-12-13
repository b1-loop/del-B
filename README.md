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
| **Demovideo** | https://github.com/b1-loop/del-B/releases/tag/v1.0 (filen `demo.mp4` under Assets) |
| **Vad som är byggt** | [Se nedan](#vad-som-är-byggt) |
| **Säkerhetsgenomgång** | [`docs/sakerhet`](docs/sakerhet/README.md) |
| **Reflektion** | [`docs/reflektion`](docs/reflektion/README.md) |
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
| `1001` | Ida | Personal | M/S Nordvåg (fartyg) | Se, logga och kommentera problem på fartyget, rätta sina egna problem under samma skift, och söka i fartygets arkiv |
| `1002` | Anton | Skiftledare | M/S Nordvåg (fartyg) | Samma som personal, och dessutom rätta alla öppna problem på fartyget, stänga problem, lämna över skiftet, kvittera en överlämning och skicka meddelanden till passagerarna |
| `1003` | Maja | Skiftledare | M/S Nordvåg (fartyg) | Samma som Anton. Två skiftledare behövs för att visa en överlämning: en lämnar över, den andra kvitterar. |
| `2001` | Omar | Personal | Terminal Göteborg | Samma som Ida, men i terminalen |
| `2002` | Elsa | Skiftledare | Terminal Göteborg | Samma som Anton, men i terminalen |
| `2003` | Johan | Skiftledare | Terminal Göteborg | Samma som Elsa |
| `3001` | Sara | Ruttansvarig | Ingen, ansvarar för rutten Göteborg–Frederikshavn | Se problemen på ruttens båda arbetsplatser, mönster och mätvärden. Får inte logga, kommentera eller stänga. |
| `9001` | Admin | Admin | Ingen | Lägga in avgångar och användare. Läsa problemen på alla arbetsplatser, arkivet, mönster och mätvärden. Får inte logga, kommentera, rätta eller stänga. Läsningen avviker från Del A (beslut 92). |

Bra att veta när du provar:

- **Varje roll ser bara sitt eget.** Ida ser fartyget och inte terminalen. Allt annat nekas av API:t, inte bara av appen. Undantaget är admin, som får läsa på alla arbetsplatser men inte ändra något.
- **Passagerarsidan kräver ingen inloggning.** Den nås med avgångens kod, på adressen `/resa/{kod}`, och visar bara avgångens aktiva meddelanden. Admin ser länken till varje avgångs sida på sin startsida.
- **Fem felaktiga lösenord i rad låser kontot i 15 minuter.** Svaret ser ut som vid fel lösenord, så att det inte går att se att kontot är låst.
- **Högst 20 inloggningsförsök per minut från samma adress.** Därefter svarar appen "För många inloggningsförsök" tills minuten har gått.
- Lösenordet är påhittat och skyddar bara testdata. Det sätts som en miljövariabel när databasen fylls och står inte i koden.

## Mätvärden
Del A:s tekniska plan har två mätvärden som ska visa om lösningen hjälper. De räknas fram ur databasen av API:t (`GET /api/routes/{id}/metrics`) och visas för den ruttansvariga längst ner på sidan Mönster.

Avläst från den driftsatta appen den 13 december 2026, för rutten Göteborg–Frederikshavn:

| Mätvärde | Resultat | Mål i Del A |
|---|---|---|
| **1. Andel återkommande problem per månad** | oktober 50 % (3 av 6), november 25 % (1 av 4), december 13 % (1 av 8) | Ska minska över tid |
| **2. Andel överlämningar som kvitteras inom 30 minuter** | 75 % (6 av 8) | Minst 90 % |

Utöver månaderna i tabellen finns januari med 0 % (0 av 1): ett enda problem, som inte var återkommande.

**Det här visar siffrorna inte.** All data är påhittad testdata som läggs in när databasen skapas. Siffrorna visar att mätningen fungerar på riktigt, mot den driftsatta databasen och med testade regler. De visar inte att lösningen hjälper. Att andelen återkommande sjunker och att överlämningarna hamnar under målet är valt i testdatan, inte uppmätt i en verksamhet. Datumen i testdatan räknas från dagen databasen fylls, så månaderna flyttar sig om databasen skapas om en annan dag.

**Så räknas de** (beslut 62 i [`docs/beslut.md`](docs/beslut.md)):

- Ett problem räknas till den månad det loggades, i svensk tid. En månad utan problem visas inte alls.
- En överlämning är i tid om den kvitterades inom 30 minuter. Exakt 30 minuter räknas som i tid.
- En överlämning som aldrig kvitteras räknas som för sen när 30 minuter har gått. Annars hade andelen kunnat bli 100 % av att ingen läser.
- Finns det inget att räkna på visas ingen andel. "0 av 0" är inte samma sak som 0 %.
- Bara den som är ansvarig för rutten, och admin, får se värdena. Alla andra får 403.

Vill du se dem själv: logga in som ruttansvarig och öppna Mönster från startsidan.

Mönstersidan visar också antal problem per kategori och, för varje fartyg och terminal, de fem vanligaste återkommande problemen under perioden.

## Vad som är byggt
Varje story har en issue och en mergad pull request. Tavlan finns i [GitHub Project](https://github.com/users/b1-loop/projects/15).

**Must-stories och missbruksberättelser som ska nekas**

| Story | Vad | Pull request |
|---|---|---|
| US-1.1 | Logga ett problem på min arbetsplats | [#56](https://github.com/b1-loop/del-B/pull/56) |
| US-1.2 | Se en hänvisning till säkerhetsrapporteringen | [#57](https://github.com/b1-loop/del-B/pull/57) |
| US-1.4 | Se öppna problem på min arbetsplats | [#52](https://github.com/b1-loop/del-B/pull/52) |
| US-1.5 | Kommentera ett problem | [#60](https://github.com/b1-loop/del-B/pull/60) |
| US-1.6 | Stänga ett problem med en kommentar | [#61](https://github.com/b1-loop/del-B/pull/61) |
| US-1.7 | Logga problem i terminalen | [#58](https://github.com/b1-loop/del-B/pull/58) |
| US-2.1 | Lämna över mitt skift | [#63](https://github.com/b1-loop/del-B/pull/63) |
| US-2.2 | Kvittera en överlämning | [#64](https://github.com/b1-loop/del-B/pull/64) |
| US-5.1 | Logga in med min egen inloggning | [#48](https://github.com/b1-loop/del-B/pull/48), [#51](https://github.com/b1-loop/del-B/pull/51), [#52](https://github.com/b1-loop/del-B/pull/52) |
| US-5.2 | Bara se min egen arbetsplats | [#53](https://github.com/b1-loop/del-B/pull/53) |
| MB-1 | Personal försöker stänga ett problem | [#61](https://github.com/b1-loop/del-B/pull/61) |
| MB-2 | Någon försöker radera ett problem | [#62](https://github.com/b1-loop/del-B/pull/62) |
| MB-3 | Läsa eller ändra problem på en annan arbetsplats | [#60](https://github.com/b1-loop/del-B/pull/60) |
| MB-6 | Gissa lösenord: fem fel låser kontot i 15 minuter | [#50](https://github.com/b1-loop/del-B/pull/50) |

**Byggt utöver Must**

| Story | Vad | Pull request |
|---|---|---|
| US-1.3 | Varning om problemet redan är loggat | [#68](https://github.com/b1-loop/del-B/pull/68) |
| US-2.3 | Påminnelse om en okvitterad överlämning | [#81](https://github.com/b1-loop/del-B/pull/81) |
| US-3.1 | Se att ett problem är återkommande | [#59](https://github.com/b1-loop/del-B/pull/59), [#70](https://github.com/b1-loop/del-B/pull/70) |
| US-3.2 | De fem vanligaste återkommande problemen per fartyg | [#71](https://github.com/b1-loop/del-B/pull/71), [#97](https://github.com/b1-loop/del-B/pull/97) |
| US-3.3 | Söka bland stängda problem | [#69](https://github.com/b1-loop/del-B/pull/69) |
| US-4.1 | Skicka ett meddelande till passagerarna | [#82](https://github.com/b1-loop/del-B/pull/82) |
| US-4.2 | Läsa meddelanden för min avgång, utan inloggning | [#83](https://github.com/b1-loop/del-B/pull/83) |
| US-4.3 | Ta bort ett meddelande | [#84](https://github.com/b1-loop/del-B/pull/84) |
| MB-4, MB-5 | Passagerarsidan lämnar inte ut interna problem, och bara skiftledaren skickar meddelanden | [#83](https://github.com/b1-loop/del-B/pull/83), [#82](https://github.com/b1-loop/del-B/pull/82) |
| Admin | Lägga in avgångar och användare | [#86](https://github.com/b1-loop/del-B/pull/86), [#88](https://github.com/b1-loop/del-B/pull/88) |
| Admin | Läsa alla problem. Finns inte i Del A (beslut 92). | [#98](https://github.com/b1-loop/del-B/pull/98) |

**Tillägg efter lärarens återkoppling på Del A** (beslut 83)

| Story | Vad | Pull request |
|---|---|---|
| Rutten | Ruttens namn bytt till Göteborg–Frederikshavn | [#94](https://github.com/b1-loop/del-B/pull/94) |
| Svårighetsgrad | Låg, Medel eller Hög på varje problem. Hög visas överst. | [#95](https://github.com/b1-loop/del-B/pull/95) |
| US-1.8, MB-7 | Rätta mitt eget problem samma skift, med spår i historiken | [#96](https://github.com/b1-loop/del-B/pull/96) |
| US-3.2 | Mönstervyn visar en egen lista per fartyg och terminal | [#97](https://github.com/b1-loop/del-B/pull/97) |

Projektstruktur, Docker, CI, driftsättning, mätvärden och säkerhetsgenomgång har egna issues och pull requests på tavlan.

## Teknik| Del | Val |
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

Körda på `main` den 13 december 2026, alla gröna:

| Tester | Antal |
|---|---|
| Enhetstester (backend) | 568 |
| Integrationstester (backend, med `WebApplicationFactory` och en riktig PostgreSQL) | 515 |
| Tester i frontend | 94 |

Testerna bevisar acceptanskriterierna och missbruksberättelserna, alltså även det som ska nekas.

## AI
AI har använts i arbetet. Vad AI gjorde och vad jag själv tog ställning till står i [AI-loggen](docs/ai-logg.md). Instruktionerna som styr AI:n finns i [CLAUDE.md](CLAUDE.md).
