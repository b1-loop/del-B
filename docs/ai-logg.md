# AI-logg – Del B

Loggen för Del A finns i [del-A/docs/ai-logg.md](https://github.com/b1-loop/del-A/blob/main/docs/ai-logg.md).

| Datum | Vad AI gjorde | Vad jag ändrade eller tog ställning till |
|---|---|---|
| 2026-12-08 | Claude Code: skapade repot del-B, flyttade epics, stories och uppgifter hit från del-A (issue #1–#42), skrev CLAUDE.md med arbetssätt och krav, och en första README och .gitignore | Jag valde ett eget repo för Del B, PostgreSQL i stället för SQL Server, Docker från start och fokus på Clean Architecture |
| 2026-12-08 | Claude Code: läste Del A och föreslog en plan i tolv steg, föreslog Render, lageruppdelningen och tre tolkningar av Del A (skrivna i `docs/beslut.md`). Skapade solution med fyra lager och två testprojekt (#30), en `HealthController` och ett första integrationstest, och förklarade varje steg | |
| 2026-12-08 | Claude Code: skrev CI-workflowen `.github/workflows/ci.yml` (#33), mergade PR #43 efter mitt godkännande och slog på branch protection för `main` via GitHubs API | |
| 2026-12-08 | Claude Code: skrev `docker-compose.yml` med PostgreSQL 17 och mallen `.env.example` (#31), skapade en lokal `.env` med slumpat lösenord, felsökte en portkrock med en annan container och bytte till port 5433 | |
