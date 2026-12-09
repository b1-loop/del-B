# AI-logg – Del B

Loggen för Del A finns i [del-A/docs/ai-logg.md](https://github.com/b1-loop/del-A/blob/main/docs/ai-logg.md).

| Datum | Vad AI gjorde | Vad jag ändrade eller tog ställning till |
|---|---|---|
| 2026-12-08 | Claude Code: skapade repot del-B, flyttade epics, stories och uppgifter hit från del-A (issue #1–#42), skrev CLAUDE.md med arbetssätt och krav, och en första README och .gitignore | Jag valde ett eget repo för Del B, PostgreSQL i stället för SQL Server, Docker från start och fokus på Clean Architecture |
| 2026-12-08 | Claude Code: läste Del A och föreslog en plan i tolv steg, föreslog Render, lageruppdelningen och tre tolkningar av Del A (skrivna i `docs/beslut.md`). Skapade solution med fyra lager och två testprojekt (#30), en `HealthController` och ett första integrationstest, och förklarade varje steg | |
| 2026-12-08 | Claude Code: skrev CI-workflowen `.github/workflows/ci.yml` (#33), mergade PR #43 efter mitt godkännande och slog på branch protection för `main` via GitHubs API | |
| 2026-12-08 | Claude Code: skrev `docker-compose.yml` med PostgreSQL 17 och mallen `.env.example` (#31), skapade en lokal `.env` med slumpat lösenord, felsökte en portkrock med en annan container och bytte till port 5433 | |
| 2026-12-08 | Claude Code: skrev entiteterna i Domain (Route, Workplace, Category, User, Departure, Issue med historik, Shift, Handover) med regler och 38 enhetstester, och gjorde flera tolkningar av Del A som står i `docs/beslut.md` (nr 13–19) | |
| 2026-12-08 | Claude Code: installerade EF Core för PostgreSQL, skrev `AppDbContext` och en konfigurationsklass per tabell, och registrerade databasen för dependency injection | |
| 2026-12-09 | Claude Code: satte upp user secrets för anslutningssträngen, installerade `dotnet-ef` och Design-paketet och skapade migreringen `InitialCreate` | |
| 2026-12-09 | Claude Code: skrev lösenordshashningen (`IPasswordHasher`), `DatabaseSeeder` med grunddata, sex exempelproblem och påfyllning av avgångar och skift, och kopplade in migrering och seed vid API-start. Besluten står i `docs/beslut.md` (nr 20–22) | |
| 2026-12-09 | Claude Code: byggde backend för inloggningen (US-5.1): Testcontainers för integrationstesterna, `IUserRepository`, `JwtTokenService`, `LoginService`, `POST /api/auth/login` och `GET /api/auth/me`, JWT-kontroll med regeln att allt kräver inloggning, samt 10 enhetstester och 27 integrationstester. Besluten står i `docs/beslut.md` (nr 23–24) | |
| 2026-12-09 | Claude Code: byggde låsningen vid upprepade felaktiga inloggningar (MB-6): regeln i `User`, migreringen `AddLoginLockoutToUsers`, ändringen i `LoginService` samt 14 enhetstester och 5 integrationstester. Skapade issue #49 om admin-funktioner och sa ifrån om ett admin-konto som ser allt. Besluten står i `docs/beslut.md` (nr 25–27) | |
| 2026-12-09 | Claude Code: skapade React-projektet (Vite, TypeScript), lade in prototypens utseende, API-klient med proxy, inloggningsvyn, inloggningsläge som överlever omladdning, routing med `react-router` och ett CI-jobb för frontend. Provade vyerna i en styrd webbläsare och hittade och rättade att bakåtknappen visade förra användarens skärm efter utloggning. Beslut 28 står i `docs/beslut.md` | |
