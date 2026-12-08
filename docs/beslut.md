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
