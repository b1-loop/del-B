# Säkerhetsgenomgång av den driftsatta appen

Genomgången gjordes den 11 december 2026 mot appens två publika adresser hos Render:
`https://serviceloggen-web.onrender.com` (frontend, nginx) och `https://serviceloggen-api.onrender.com` (API:t).

Den är gjord med hjälp av AI (Claude Code). AI skrev och körde proven med curl, föreslog lagningarna och skrev koden.
Jag valde vad som skulle lagas. Valen står i `docs/beslut.md`, beslut 63 till 66.

## Sammanfattning

Behörigheten höll. Inget prov kom åt data utan inloggning, med fel roll eller på fel arbetsplats, och inget gick att radera.
Åtta saker hittades runt omkring. Fem är lagade, två är minskade och en är kvar som en medveten avvägning.

| # | Fynd | Läge |
|---|---|---|
| 1 | Paket med kända sårbarheter | Lagat |
| 2 | Inga säkerhetsrubriker | Lagat |
| 3 | Svar från API:t kunde sparas i webbläsarens cache | Lagat |
| 4 | Kontospärren kan användas för att låsa ute en kollega | Minskat, går inte att ta bort helt |
| 5 | Inget tak för inloggningsförsök per avsändare | Lagat |
| 6 | En token gäller i 12 timmar och kan inte dras in | Kvar, medveten avvägning |
| 7 | API:t gick att anropa direkt, förbi nginx | Lagat |
| 8 | Felsvar på engelska med namn på interna klasser | Lagat |

## Hur genomgången gjordes

- Med curl, från en dator, mot den driftsatta appen. Inloggad som fyra av testkontona: personal på fartyget, skiftledare på fartyget, personal i terminalen och ruttansvarig.
- Bara mot de två adresserna ovan, som är mina egna. Inga belastningsprov.
- Beroenden kontrollerades med `dotnet list package --vulnerable --include-transitive` och `npm audit`.
- Ett prov gjordes i en webbläsare utan fönster (Edge), för att se hur HTML i ett textfält visas.

Genomgången är inte ett penetrationstest. Den prövar det som acceptanskriterierna och missbruksberättelserna lovar, och det som syns utifrån med enkla medel.

## Det som höll

| Prov | Resultat |
|---|---|
| 18 adresser utan token | 401 på alla. Bara hälsokontrollen `/api/health` är öppen, med flit. |
| Token med ändrad signatur, utbytt roll, algoritmen `none`, skräp, tom | 401 på alla fem |
| Fel roll: personal stänger ett problem (MB-2), personal lämnar över ett skift, ruttansvarig loggar, kommenterar och stänger, personal och skiftledare ser mönster och mätvärden | 403 på alla |
| Fel arbetsplats (MB-3): personal på fartyget ser, söker, loggar och kommenterar i terminalen, skiftledare på fartyget stänger i terminalen | 403 på alla |
| Någon annans problem jämfört med ett problem som inte finns | Samma svar. Det går inte att se vilka nummer som finns. |
| `DELETE`, `PUT` och `PATCH` på ett problem | 405. Problemet fanns kvar efteråt. |
| Antalet öppna problem före och efter alla nekade försök | Oförändrat |
| Sex felaktiga inloggningar på ett konto, sedan rätt lösenord (MB-6) | 401 även med rätt lösenord. Svaret är detsamma som vid fel lösenord, så det syns inte att kontot är låst. Ett annat konto kunde logga in under tiden. |
| Fel lösenord jämfört med ett konto som inte finns | Samma svar. Ingen tydlig skillnad i svarstid på tre mätningar. |
| Tomma fält, för lång text, kategori som inte finns | 400 med svenska felmeddelanden per fält |
| Anrop som försöker sätta arbetsplats, status och loggare själv | Fälten ignoreras |
| Stänga utan kommentar, stänga två gånger, kommentera ett stängt problem | 400 |
| Stänga med gammalt versionsnummer | 409 |
| Sökning med apostrof och med SQL:s jokertecken | Tomt svar, inget fel |
| Kropp på 2 MB | 413 |
| http i stället för https | 301 till https, på båda adresserna |
| Swagger och OpenAPI | Finns inte |
| `/.env`, `/.git/config`, `/appsettings.json` på frontend | Appens vanliga startsida. Filerna finns inte i containern. |
| CORS: anrop med en främmande `Origin` | Inga `Access-Control`-rubriker. Andra sajter får inte läsa svaren. |
| `npm audit` | 0 sårbarheter |
| HTML i ett textfält (`<script>` och `<img onerror>`) | Sparas som text och lämnas som JSON. I webbläsaren visas texten ordagrant med taggarna synliga. Inget skript kördes och inget bildelement skapades. |

## Fynden

### 1. Paket med kända sårbarheter (lagat)

`dotnet list package --vulnerable` visade två:

- `Microsoft.Bcl.Cryptography` 10.0.2 (CVE-2026-128145, hög). Paketet kom in indirekt genom JWT-biblioteket.
- `Microsoft.Extensions.Identity.Core` 10.0.15 (CVE-2026-136581, måttlig). Vi använder bara lösenordshashningen ur paketet.

**Lagning:** båda till 10.0.16, tillsammans med tre andra Microsoft-paket. Det indirekta paketet tvingas upp med en egen rad i `Serviceloggen.Infrastructure.csproj`, med en kommentar om när raden kan tas bort.

Inga attacker provades. Att vi var sårbara i praktiken är inte visat, bara att versionerna stod på listan.

### 2. Inga säkerhetsrubriker (lagat)

Varken frontend eller API:t skickade någon av rubrikerna som talar om för webbläsaren hur sidan får användas.

**Lagning:** nginx skickar nu fem rubriker på alla svar (`frontend/nginx/default.conf.template`):

| Rubrik | Vad den gör |
|---|---|
| `Strict-Transport-Security: max-age=31536000` | Webbläsaren använder alltid https hit, i ett år |
| `X-Content-Type-Options: nosniff` | Webbläsaren gissar inte filtyp |
| `X-Frame-Options: DENY` | Sidan får inte visas i en ram på en annan sajt |
| `Referrer-Policy: no-referrer` | Andra sajter får inte veta vilken adress användaren kom från |
| `Content-Security-Policy` | Sidan får bara ladda skript och göra anrop mot sin egen adress. Stilmallar och typsnitt tillåts även från Google Fonts. |

Provat i en webbläsare: appen fungerar som förut under regeln, och ett skript som sköts in i sidan för att prova skyddet kördes inte.

### 3. Svar från API:t kunde sparas i cache (lagat)

Svaren saknade `Cache-Control`. Listor med problem kunde då bli kvar i webbläsarens cache på en delad dator.

**Lagning:** API:t skickar `Cache-Control: no-store` på alla svar, även felsvar (`Program.cs`).

### 4. Kontospärren kan låsa ute en kollega (minskat)

Den som kan ett anställningsnummer kan göra fem felaktiga försök och låsa kontot i 15 minuter. Det följer av MB-6 i Del A och går inte att ta bort utan att ta bort spärren.

**Minskning:** taket i fynd 5 begränsar takten. En avsändare kan låsa högst fyra konton i minuten. Ett enskilt konto går fortfarande att låsa.

### 5. Inget tak per avsändare (lagat)

Spärren skyddar ett konto i taget. Ingenting hindrade en avsändare från att pröva ett lösenord mot många konton.

**Lagning:** inloggningen tar emot högst 20 försök per minut från samma adress och svarar sedan 429 (`LoginRateLimit.cs`). Taket gäller även rätt lösenord, och stoppade försök räknas inte mot kontospärren.

Det svåra var att veta vem avsändaren är. API:t ligger bakom nginx och ser bara nginx egen adress. Lösningen har tre led:

1. API:t tar bara emot anrop med den delade nyckeln (fynd 7). Då kan ingen annan än nginx tala om vem besökaren är.
2. nginx skickar besökarens adress i rubriken `X-Client-Address`.
3. Adressen tas ur `CF-Connecting-IP`, som Renders proxy (Cloudflare) sätter.

Det tredje ledet mättes i drift, eftersom Renders dokumentation inte beskriver det. Mätningen gjordes med en tillfällig mätpunkt i nginx, som nu är borttagen:

| Rubrik | Vad nginx såg | Går att förfalska? |
|---|---|---|
| Avsändaradressen | Alltid Renders egen proxy | Oanvändbar, samma för alla |
| `X-Forwarded-For` | En påhittad adress hamnade först, före den riktiga | Ja |
| `CF-Connecting-IP` | Den riktiga adressen | Nej. Ett anrop som själv skickar rubriken stoppas av Cloudflare. |
| `True-Client-IP` | Den riktiga adressen | Nej. En påhittad skrevs över. |

Det vanliga valet, första adressen i `X-Forwarded-For`, hade alltså gett ett tak som går att kringgå med en enda rubrik.

Siffran 20 är en bedömning. Ett fartyg delar troligen en adress utåt, och vid skiftbyte loggar många in samtidigt. Den står i `appsettings.json` och går att ändra utan att röra koden.

### 6. En token gäller i 12 timmar och kan inte dras in (kvar)

En token gäller lika länge som ett skift och sparas i webbläsarens `sessionStorage`. Den som kommer över en token kan använda den tills den går ut. Det var känt och valt redan i beslut 24 och 28.

Ingen kod ändrades. Tre av de andra lagningarna minskar risken: regeln för innehåll (fynd 2) gör det svårare att stjäla en token med inskjuten kod, nyckeln (fynd 7) gör att en stulen token inte går att använda direkt mot API:t, och `no-store` (fynd 3) håller svaren borta från cachen.

Den riktiga lagningen är refresh tokens: en kort token och en längre som sparas i databasen och kan dras in. Det är ett större bygge som inte ryms i den här versionen.

### 7. API:t gick att anropa direkt (lagat)

Hos Render har API:t en egen publik adress. Vem som helst kunde anropa det där och gå förbi nginx. På gratisnivån finns inget privat nät mellan tjänsterna.

**Lagning:** API:t kräver en delad nyckel i rubriken `X-Proxy-Key`, som bara nginx har (`ProxyKeyMiddleware.cs`). Render skapar nyckeln och delar den mellan tjänsterna genom `render.yaml`, så den står aldrig i repot. Hälsokontrollen är undantagen, eftersom Render anropar den direkt. Nyckeln ersätter inte inloggningen. Den kommer före.

### 8. Felsvar på engelska med interna klassnamn (lagat)

Ett anrop med trasig JSON eller fel datatyp fick ASP.NET:s standardsvar, som nämnde klassnamn och var i texten tolkningen gick fel.

**Lagning:** `InvalidRequestResponse.cs` svarar med en allmän text på svenska. Fel på fält med egna regler lämnas som förut.

## Före och efter

Samma anrop, mot driften, före och efter lagningarna.

| Anrop | Före | Efter |
|---|---|---|
| Lista problem direkt mot API:ts adress, utan token | 401 | 403 |
| Logga in direkt mot API:ts adress, med rätt lösenord | 200 | 403 |
| Logga in genom appen | 200 | 200 |
| Rubriker på startsidan | Inga säkerhetsrubriker | Alla fem |
| Rubriker på ett svar från API:t | Ingen `Cache-Control` | `Cache-Control: no-store` |
| Trasig JSON | `"The JSON value could not be converted to Serviceloggen.Application.Issues.LogIssueRequest. Path: $.categoryId \| LineNumber: 0 \| BytePositionInLine: 19."` | `"Anropet gick inte att läsa"` |

Taket (fynd 5) provades i drift efter att det driftsatts, med felaktiga försök mot ett anställningsnummer som inte finns:

| Prov | Svar |
|---|---|
| 22 felaktiga försök i rad genom appen | 401 tjugo gånger, sedan 429 med `Retry-After: 60` |
| Samma avsändare lägger till en påhittad `X-Forwarded-For` eller en egen `X-Client-Address` | 429 |
| Rätt lösenord medan taket är nått | 429 |
| En annan adress än inloggningen under tiden | Svarar som vanligt, inget tak där |
| Rätt lösenord efter en dryg minut | 200 |

Att en annan besökare har en egen räknare gick inte att prova i drift från en enda dator. Det är provat lokalt i Docker, genom nginx, och i de automatiska testerna.

## Automatiska tester

Lagningarna i API:t hålls fast av 36 nya integrationstester: `SecurityHeadersTests`, `InvalidRequestTests`, `ProxyKeyTests` och `LoginRateLimitTests`.

## Fel i själva genomgången

Genomgången gick inte rakt. Det här blev fel på vägen:

- **Första körningen mätte fel sak.** Tretton prov skickade text med å, ä och ö i fel teckenkodning. De fick 400 för trasig JSON innan behörigheten ens prövades, och såg ut som om de nekades. De kördes om med rätt kodning och gav då 403.
- **Ett prov stoppades av Render, inte av appen.** Sökningen med `' OR 1=1 --` fick 403 från Renders eget skydd. Det säger ingenting om appen. Sökningen provades i stället med en ensam apostrof och med jokertecken.
- **AI lovade en enkel lagning som inte fanns.** Taket per avsändare skulle lagas "med .NET:s inbyggda begränsare". Först när anropens väg gicks igenom stod det klart att API:t inte ser besökarens adress, och att fynd 4, 5 och 7 hänger ihop. AI rekommenderade då att bara dokumentera. Jag valde att bygga.
- **En kommentar i koden påstod mer än proven visade**, om vad `Retry-After` betyder. Den rättades.

## Det som inte är visat

- **Skyddet i fynd 5 vilar på Cloudflare.** Att `CF-Connecting-IP` inte går att förfalska är mätt en gång, från en dator. Render lovar det inte i sin dokumentation. Saknas rubriken en dag hamnar alla i samma fack. Då blir taket trängre för alla, inte verkningslöst.
- **nginx-inställningarna har inga automatiska tester.** Rubrikerna, nyckeln och adressen är provade för hand i Docker och i drift. CI bygger inte Docker-imagen.
- **Körmiljöns version hos Render är inte kontrollerad.** Sårbarheten i fynd 1 finns också i .NET:s körmiljö till och med 10.0.15. Imagen byggs om vid varje driftsättning, men vilken version den får har jag inte sett.
- **Om nyckeln läcker** är fynd 7 öppet igen tills den byts hos Render. Det finns ingen rutin för att byta den.
- **Typsnitten hämtas från Google Fonts.** Varje besökares webbläsare gör ett anrop till en tredje part.
- **Det här var ingen oberoende granskning.** Samma AI som skrev koden letade efter felen.

## Tillägg: den publika passagerarsidan

Det här avsnittet skrevs 2026-12-11, efter själva genomgången, när passagerarsidan byggdes (US-4.2). Den är appens första yta som går att nå utan inloggning, utöver inloggningen själv.

**Vad som öppnades:** `GET /api/public/departures/{kod}/messages` och sidan `/resa/{kod}`.

**Hoten** kommer från missbruksberättelserna MB-4 och MB-5 i Del A:

| Hot | Skydd | Bevis |
|---|---|---|
| Gissa koder för att hitta avgångar | Koden är åtta slumpade tecken ur 31, ungefär 850 miljarder möjliga. Den slumpas med operativsystemets säkra slumpkälla. | Enhetstester för kodens form |
| Prova koder på löpande band | Tak på 60 anrop per minut och avsändare, sedan 429 | Integrationstest med taket sänkt till tre |
| Läsa interna problem eller namn genom svaret | Svaret byggs av en egen läsmodell med bara rutt, avgångstid, text och tid | Ett test läser av exakt vilka fält svaret har och letar efter avsändarens namn |
| Få veta om en kod finns | Okänd kod, fel form, stora bokstäver och ett id-nummer ger samma 404 | Integrationstest med fem värden |
| Nå andra endpoints utan inloggning | Bara `PublicController`, inloggningen och hälsokontrollen är öppna | Ett test frågar API:t vilka endpoints som finns och anropar var och en utan token. Det blev rött när en controller öppnades med flit. |
| Lägga in kod i ett meddelande som körs hos passagerarna | Texten ritas som text av React, och säkerhetsrubriken (CSP) förbjuder skript som inte är appens egna | Webbläsarprov, se nedan |

**Webbläsarprovet** gjordes lokalt mot en tillfällig databas. En skiftledare skickade meddelandet `<script>window.__hacked = 1</script><img src=x onerror="window.__hacked = 1"><b>fet</b>`. På passagerarsidan syntes det tecken för tecken som text. `window.__hacked` var odefinierad, och korten innehöll inga `script`-, `img`- eller `b`-element. Anropet till API:t gick utan token, även från en webbläsare där en skiftledare var inloggad.

**Prov i drift**, gjorda med curl genom appens adress samma dag, efter driftsättningen:

| Prov | Resultat |
|---|---|
| Okänd kod | 404, "Avgången hittades inte" |
| Ett id-nummer i stället för en kod | 404 |
| Direkt mot API:ts adress, förbi appen | 403 |
| Riktig kod, utan token | 200, med fälten `routeName`, `departsAt` och `messages` |
| 70 anrop i följd från samma avsändare | 55 fick 404, sedan 15 fick 429 |
| Svaret över taket | 429, "För många anrop", `Retry-After: 60` |
| Inloggning medan det publika taket var nått | 200 |

Taket slog till på anrop 56 i serien. Några anrop till samma endpoint hade gjorts strax innan, så summan stämmer med 60 inom ett par anrop. Exakt hur många som föll i samma minut räknades inte. Att inloggningen gick igenom visar att de två taken räknas var för sig.

**Att ta bort ett meddelande** (US-4.3) lades till direkt efteråt. `DELETE /api/messages/{id}` är API:ts enda DELETE och kräver skiftledare på meddelandets fartyg. Den raderar ingenting: raden märks som borttagen. Ett test frågar API:t vilka endpoints som finns och blir rött om en annan DELETE läggs till.

**Det som inte är visat:**

- **Sidan med ett riktigt meddelande är inte provad i drift.** Det hade lagt ett provmeddelande i driftens data. Det är provat lokalt.
- **CSP provades inte för sig.** Lokalt körs appen utan nginx, så där var det bara React som stoppade skriptet. Rubriken finns i drift sedan fynd 2.
- **Taket räknas per API-process**, i minnet, som inloggningstaket.
- **Flera passagerare kan dela adress** genom fartygets nät. Då delar de också på de 60 anropen. Talet är inte mätt mot verklig användning.
- **Koden går inte att byta.** Den som en gång har fått länken kan läsa avgångens meddelanden så länge de visas.

## Tillägg: admin lägger in användare

Admin kan sedan #85 skapa konton genom `POST /api/admin/users`. Det är den känsligaste endpointen i API:t, eftersom den delar ut inloggningar.

| Hot | Skydd | Bevis |
|---|---|---|
| Någon annan än admin skapar konton | Rollen kontrolleras i tjänsten, före allt annat | Personal, skiftledare och ruttansvarig får 403 på alla tre endpoints, och 401 utan token. Inget sparas. |
| Admin, eller någon som kommit över admins konto, skapar fler admin-konton | Bara Personal och Skiftledare går att lägga in | `"role": "Admin"` och `"RouteManager"` ger 400 |
| Admin väljer lösenordet och kan logga in som personen | API:t slumpar lösenordet. Ett medskickat `password` struntas i. | Test: det medskickade lösenordet går inte att logga in med |
| Lösenordet går att gissa | 16 tecken ur 31, från `RandomNumberGenerator`. Fem fel låser kontot (MB-6). | Tusen lösenord i rad är olika |
| Lösenordet läcker ur databasen eller listan | Bara hashen sparas. Listan hämtar aldrig hashen, och läsmodellen har inget fält för den. | Test: ordet "password", lösenordet och hashen finns inte i listans svar |
| Lösenordet blir kvar i en cache eller i webbläsaren | Svaret har `Cache-Control: no-store`. Appen håller det bara i sidans minne. | Webbläsarprov: lösenordet finns inte i `localStorage`, `sessionStorage` eller kakor, och är borta från sidan efter "Klar, dölj lösenordet" |
| Ett befintligt konto skrivs över | Unikt index i databasen, och 409 | Numren 1001 och 9001 ger 409, och de gamla lösenorden gäller. Två anrop samtidigt: exakt ett går igenom. |
| Den som inte är admin får veta vilka nummer som finns | Behörigheten kontrolleras före numret | Personal med ett upptaget nummer får 403, inte 409 |
| Ett namn med HTML körs som kod i listan | React skriver ut namnet som text | Webbläsarprov: `<img src=x onerror=...>` visades som text och koden kördes inte |

**Webbläsarprovet** kördes lokalt mot en tillfällig databas: en ny användare lades in, loggade in med det slumpade lösenordet och såg sin arbetsplats. När samma användare skrev adressen `/anvandare` visades bara "Bara admin får lägga in användare."

**Det som inte är visat, och det som är kvar:**

- **Ingen användare är inlagd i drift.** Ett konto går inte att ta bort, så ett provkonto hade legat kvar. I drift är bara listan och de nekade anropen provade.
- **Lösenordet står på admins skärm** tills det döljs, och admin måste lämna det vidare på något sätt utanför appen.
- **Användaren kan inte byta lösenord**, och det finns inget krav på byte vid första inloggningen. Admin har alltså sett ett lösenord som fortsätter gälla.
- **Ett konto kan inte stängas av eller ändras.** Den som slutar har kvar sin inloggning tills någon ändrar i databasen.
- **Det sparas inte vem som lade in ett konto eller när.**
- **Att lösenordet aldrig hamnar i en logg har inget test.** Koden är läst: API:t loggar inte anropens eller svarens innehåll.
- **Admins token gäller i 12 timmar** (fynd 6). Den som kommer över den kan skapa konton under den tiden, men bara för personal och skiftledare.

## Tillägg: admin läser alla problem

Admin får sedan #87 läsa problemen på alla arbetsplatser, med historik och arkiv, och mönster och mätvärden för alla rutter. Det avviker från Del A:s behörighetsmatris, som säger att admin inte ser några problem (beslut 92).

**Vad det ändrar för säkerheten:** förut fanns inget konto som såg mer än en arbetsplats eller en rutt. Nu ser ett konto allt, med namnen på dem som har loggat och kommenterat. Adminkontot var redan det känsligaste, eftersom det skapar inloggningar. Nu är det också det som läcker mest om någon kommer över det.

| Hot | Skydd | Bevis |
|---|---|---|
| Admin, eller någon som kommit över admins konto, ändrar problem | Reglerna för att logga, ändra och stänga räknar upp sina roller, och admin står inte där. Ändringen i #87 rör bara läsregeln. | Integrationstest: logga, kommentera, rätta, stänga, lämna över, kvittera, skicka och ta bort meddelande ger 403 med giltig kropp, och antalet problem, händelser, överlämningar och meddelanden är oförändrat efteråt |
| Läsrätten för admin öppnar samma väg för andra roller | Admin har en egen gren i regeln. Sista grenen nekar alla roller som inte nämns. | Integrationstest: personal och skiftledare nekas terminalen på samma rutt, listan över arbetsplatser, mönstren och mätvärdena. En ruttansvarig för en annan rutt nekas. |
| En ruttansvarig får en annan rutts mönster genom frågan som hämtar en rutt utan att kontrollera ansvarig | Bara admins gren i `RouteAccess` ställer den frågan | Enhetstest: frågan ställs aldrig för en ruttansvarig. När regeln ändrades med flit blev sex tester röda. |
| Admin tar reda på vilka arbetsplatser och rutter som finns genom att prova nummer | Admin får ändå listan över alla. Ett nummer som inte finns ger 403, som för alla andra, och inte 404 eller 500. | Integrationstest med sex adresser |
| Appen visar knappar som API:t nekar | Formulären ritas bara för personal och skiftledare, och knappen Rätta styrs av API:ts svar | Webbläsarprov: admin ser inga formulär och inga knappar på ett problem. `/logga` och `/meddelande` skickar till startsidan. |

**Webbläsarprovet** kördes lokalt mot en tillfällig databas. Admin öppnade båda arbetsplatserna, ett problem, arkivet och mönstervyn. Antalet problem och händelser i databasen var detsamma före och efter.

**Läsprov mot den driftsatta appen**, med curl den 13 december 2026, efter att #87 var driftsatt. En inloggning som admin (9001) och en som personal (1001), sedan bara `GET`. Inget skrevs.

| Anrop | Som admin | Som personal |
|---|---|---|
| `GET /api/me/workplaces` | 200, båda arbetsplatserna med antal öppna problem | 403 |
| `GET /api/workplaces/{fartyg}` och `/issues` | 200, 3 öppna problem | – |
| `GET /api/workplaces/{terminal}/issues` | 200, 2 öppna problem | 403 |
| `GET /api/issues/{id}` | 200, historiken finns och `canCorrect` är `false` | – |
| `GET /api/issues/search` för fartyget | 200, 11 träffar | – |
| `GET /api/routes/{id}/patterns` | 200, en lista per arbetsplats | 403 |
| `GET /api/routes/{id}/metrics` | 200 | 403 |
| En arbetsplats och en rutt som inte finns (fyra adresser) | 403 på alla | – |
| `GET /api/me/workplace`, `/api/me/shift`, `/api/handovers/pending`, `/api/handovers/sent` | 403 på alla | – |
| `GET /api/me/workplaces` utan token | 401 | |

Ett streck betyder att anropet inte gjordes för den rollen i det här provet.

**Det som inte är visat, och det som är kvar:**

- **Att admin nekas att skriva är inte provat med curl mot den driftsatta appen.** Läsningen är provad där, se tabellen nedan. Skrivförsöken är bara provade med automatiska tester, eftersom ett försök som mot förmodan gick igenom hade lämnat provdata i driften. Tabellen "Före och efter" längre upp gäller läget före #87.
- **Raden om `PUT` under "Det som höll" stämmer inte längre.** Den säger att `PUT` på ett problem ger 405. Sedan #91 finns `PUT /api/issues/{id}` för att rätta ett öppet problem. Den är provad med automatiska tester, men inte med curl mot driften.
- **Det sparas inte vad admin har läst.** Det finns ingen logg över läsningar, för någon roll.
- **Admins token gäller i 12 timmar** (fynd 6). Den som kommer över den kan läsa allt under den tiden.
- **Testlösenordet för admin står öppet i README**, som för alla testkonton. Det går bra eftersom all data är påhittad. Med riktig data hade adminkontot behövt ett eget lösenord och helst inloggning i två steg.
## Spår i driften

Genomgången lämnade två spår i testdatan: det stängda problemet nr 19, "Sakerhetsprov XSS", som ligger i arkivet för fartyget, och adminkontot som var låst i 15 minuter.

## Köra om proven

```bash
# Utan token: ska ge 401
curl -s -o /dev/null -w '%{http_code}\n' https://serviceloggen-web.onrender.com/api/workplaces/1/issues

# Direkt mot API:t: ska ge 403
curl -s -o /dev/null -w '%{http_code}\n' https://serviceloggen-api.onrender.com/api/workplaces/1/issues

# Rubrikerna på startsidan
curl -s -o /dev/null -D - https://serviceloggen-web.onrender.com/

# Sårbara paket
dotnet list backend/Serviceloggen.sln package --vulnerable --include-transitive
```
