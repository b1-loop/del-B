# Serviceloggen – Del B: bygg och leverera

> **Fiktivt case** inspirerat av Stena Line och byggt på offentlig information. Företaget har inte beställt något. Alla personer, fartyg och all data är påhittade. Ingen logotyp används, och inga av företagets riktiga system har testats.

Serviceloggen är en mobilanpassad webbapp där personalen loggar service- och komfortproblem på sitt fartyg eller i sin terminal, och där skiftledaren stänger problem och lämnar över de öppna till nästa skift.

| | |
|---|---|
| **Del A – analys, design och plan** | https://github.com/b1-loop/del-A |
| **Klickbar prototyp (Del A)** | https://b1-loop.github.io/del-A/docs/05-design/ |
| **GitHub Project** | https://github.com/users/b1-loop/projects/15 |
| **Driftsatt app** | Kommer |

## Teknik
| Del | Val |
|---|---|
| Backend | .NET 10 Web API, Clean Architecture |
| Databas | PostgreSQL med Entity Framework Core |
| Frontend | React + TypeScript |
| Drift | Docker och GitHub Actions |

README:n fylls på under bygget med testkonton, hur man kör lokalt och mätvärden.

## AI
AI har använts i arbetet. Vad AI gjorde och vad jag själv tog ställning till står i [AI-loggen](docs/ai-logg.md). Instruktionerna som styr AI:n finns i [CLAUDE.md](CLAUDE.md).
