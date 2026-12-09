# Beslut i Del B

Här skrivs varje beslut ner som avviker från Del A eller som inte var bestämt där, med datum och skäl. Listan är underlag till reflektionen.

Kolumnen "Vem" visar om förslaget kom från mig eller från AI (Claude Code). Besluten har jag fattat själv.

| # | Datum | Beslut | Skäl | Avviker från Del A? | Vem |
|---|---|---|---|---|---|
| 1 | 2026-12-08 | **PostgreSQL** i stället för SQL Server (med EF Core och Npgsql). | Postgres är enklare och billigare att köra i Docker och i drift. | Ja. `06-teknisk-plan.md` säger SQL Server. | Mitt beslut. |
| 2 | 2026-12-08 | **Docker från start:** Postgres körs lokalt med `docker compose`, och API och frontend får egna Dockerfiles. | Samma miljö lokalt och i drift. | Nej, Del A säger inget om Docker. | Mitt beslut. |
| 3 | 2026-12-08 | **Driftsättning på Render.** | Render kör Docker-containrar direkt, har hanterad Postgres och går att driftsätta till från GitHub Actions. Azure hade varit närmare ett riktigt företag men har fler delar att sätta upp och förklara. | Nej, Del A säger inget om driftmiljö. | AI föreslog, jag valde. |
| 4 | 2026-12-08 | **Clean Architecture med fyra projekt:** Domain, Application, Infrastructure och Api, plus ett projekt för enhetstester och ett för integrationstester. Beroenden pekar bara inåt mot Domain. | Tydliga lager som går att förklara var för sig. | Nej, Del A beskriver bara "ASP.NET Core Web API". | Mitt beslut om Clean Architecture, AI föreslog uppdelningen. |
| 5 | 2026-12-08 | **Controllers** i stället för minimal APIs. | En klass per resurs är lättare att läsa och förklara för en nybörjare. | Nej. | AI föreslog, jag valde. |
| 6 | 2026-12-08 | **Ett repository per huvudentitet**, inget generiskt repository. Inget MediatR, CQRS eller AutoMapper. | Projektet är litet. Mönster införs bara om de gör nytta. | Nej. | AI föreslog, jag valde. |
| 7 | 2026-12-08 | **Inbyggd validering** i stället för ett extra valideringspaket. | Ett paket mindre att förklara. Reglerna som hör till verksamheten ligger ändå i domänen. | Nej. | AI föreslog, jag valde. |
| 8 | 2026-12-08 | **Markeringen "återkommande" byggs i backend** fast US-3.1 är Should. Mönstervyn och arkivet byggs inte. | Mätvärde 1 (andel återkommande problem) bygger på `isRecurring`, och US-1.4 (Must) sorterar återkommande problem först. | Delvis. Regeln byggs tidigare än MoSCoW-ordningen säger. | AI föreslog, jag valde. |
| 9 | 2026-12-08 | **Ingen svårighetsgrad** (Låg, Medel, Hög). | Den nämns bara i kundens svar till andra i klassen (S3, S8) och finns inte i mina stories eller i ER-diagrammet. | Nej. | AI föreslog, jag valde. |
| 10 | 2026-12-08 | **Rutten heter Göteborg–Kiel** i seed-datan. | Det är namnet i mina stories och wireframes. Göteborg–Frederikshavn kommer från ett svar till andra i klassen (S5). | Nej. | AI föreslog, jag valde. |
| 11 | 2026-12-08 | **Branch protection på `main`:** ändringar kräver en PR, kontrollen "Bygg och testa backend" måste vara grön, regeln gäller även administratörer, och force push och radering är avstängt. Ingen godkännande granskning krävs. | GitHub upprätthåller då att CI är grön före merge. Granskning av någon annan går inte att kräva när jag arbetar ensam. | Nej. | AI föreslog, jag valde. |
| 12 | 2026-12-08 | **Skift med start- och sluttid**, enligt Del A. Alternativet var att stryka tabellen `SHIFT` och koppla överlämningen direkt till arbetsplatsen. | Följer ER-diagrammet och regeln "eget skift" i behörighetsmatrisen. Nackdelen är att skiften måste seedas och att demon beror på klockan. | Nej. | AI rekommenderade det enklare alternativet, jag valde att följa Del A. |
| 13 | 2026-12-08 | **"Pågående avgång"** betyder från avgångstid till ankomsttid. Ligger fartyget i hamn sparas problemet utan avgång. | Del A definierar inte begreppet. | Nej, en tolkning. | AI:s tolkning. Jag har inte ändrat den. |
| 14 | 2026-12-08 | **Fältet `publicCode` på avgången byggs inte nu.** | Det används bara av passagerarsidan, som är Could. | Ja, fältet finns i ER-diagrammet. | AI:s förslag. Jag har inte ändrat det. |
| 15 | 2026-12-08 | **Maxlängder:** plats 100 tecken, beskrivning och kommentarer 1000 tecken. | Databasen behöver en gräns, och utan den kan orimligt långa texter skickas direkt till API:t. | Nej, Del A anger inga längder. | AI:s förslag. Jag har inte ändrat det. |
| 16 | 2026-12-08 | **Ett stängt problem kan inte kommenteras.** | US-1.5 säger "ett öppet problem". Kommer felet tillbaka loggas ett nytt problem. | Nej, en tolkning. MB-2 kan läsas åt andra hållet. | AI:s tolkning. Jag har inte ändrat den. |
| 17 | 2026-12-08 | **Kommentaren är alltid obligatorisk vid en överlämning.** | Ger en enkel regel. US-2.1 nämner kommentaren i båda kriterierna. | Nej, en tolkning. | AI:s tolkning. Jag har inte ändrat den. |
| 18 | 2026-12-08 | **Man kan inte kvittera sin egen överlämning, och den första kvitteringen gäller.** | Kvitteringen ska visa att någon annan har läst, och mätvärde 2 ska inte kunna skrivas över. | Nej, en tolkning. | AI:s tolkning. Jag har inte ändrat den. |
| 19 | 2026-12-08 | **Ett skift kan bara lämnas över en gång** (unikt index i databasen). | ER-diagrammet säger "noll eller en" överlämning per skift. | Nej. | AI:s tolkning. Jag har inte ändrat den. |
