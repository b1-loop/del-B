# Reflektion – Serviceloggen, Del B

**Så här är texten skriven:** jag svarade på frågor från AI (Claude Code) i chatten, och AI skrev rent mina svar till den här texten. Åsikterna och valen är mina. Nummer på beslut och kort är hämtade ur repot, främst [`docs/beslut.md`](../beslut.md).

## Vad jag byggde

Serviceloggen är en plattform där personalen loggar problem och följer upp dem, i stället för att det sker muntligt. Caset är påhittat och inspirerat av Stena Line.

## De viktigaste designbesluten

### Allt går att spåra och inget förloras

Det viktigaste beslutet är att allt går att spåra och att inget förloras. Då behöver överlämningen inte tas muntligt.

I systemet betyder det att ett problem inte kan raderas, att historiken bara går att lägga till i, och att varje händelse har namn och klockslag. Vid en överlämning följer alla öppna problem med.

### Clean Architecture

Backend är uppdelad i lagren Domain, Application, Infrastructure och Api. Uppdelningen var en vinst. Det är lätt att byta ut eller lägga till delar i framtiden, och det är lättare för någon ny att förstå koden.

Nackdelen är att det tar mycket mer tid.

### Admin får bara läsa

Admin ska bara kunna läsa, eftersom det är skiftledaren som har ansvaret.

Först bad jag om ett admin-konto med fler rättigheter. Det krockade med kundens svar om att bara skiftledaren stänger problem och skickar meddelanden, så det blev inte så (beslut 27). Senare bestämde jag att admin ändå ska få läsa alla problem (beslut 92). Det avviker från behörighetsmatrisen i Del A.

## Vad kundsvaren ändrade

Kundens svar ändrade en del av det jag först hade tänkt. Det som ändrade mest var att inget får försvinna. Fokus var hela tiden att systemet ska vara lätt att använda.

### Fartyg och avgång

En avgång är en sak och ett fartyg en annan. De hör ihop, men fartyget måste kontrolleras före avgång. Därför hör ett problem till fartyget och inte till avgången.

### Regler som kom sent

Tre regler lades till efter lärarens återkoppling på Del A, när mycket redan var byggt: svårighetsgrad (#90), att rätta ett problem (#91) och mönster per fartyg (#92). Det gick ganska lätt, eftersom projektet följer Clean Architecture.

## Avvägningar

- **PostgreSQL i stället för SQL Server (beslut 1).** Det tycker jag var rätt val. Skälet i beslutsloggen är att PostgreSQL är enklare och billigare att köra i Docker och i drift.
- **En användare kan inte byta lösenord, och ett konto kan inte stängas av (beslut 82).** Det är jag minst nöjd med. Det hade inte dugt i ett riktigt system.
- **Inget MediatR, CQRS eller AutoMapper (beslut 6).** Det är jag också mindre nöjd med. Jag tycker att projektet hade blivit bättre med dem: MediatR hjälper med anropen, CQRS delar upp läsning och kommandon så att de kan optimeras var för sig, och AutoMapper mappar data. Nu anropar projektet tjänsterna direkt och kopierar fälten för hand.

## Nästa version

Det första jag skulle bygga är:

1. Att en användare kan byta lösenord och att ett konto kan stängas av.
2. En logg över vem som har läst vad.

Jag skulle också införa MediatR, CQRS och AutoMapper. Att göra det i efterhand är ett stort arbete, så det ryms inte i den här versionen. Enligt AI:s bedömning är AutoMapper minst arbete, eftersom läsmodellerna kan bytas en i taget. MediatR och CQRS är mer: varje metod i tjänsterna blir en egen klass, och de flesta enhetstester behöver skrivas om, eftersom de skapar tjänsterna direkt.

## Att arbeta med AI

Det blev enklare att koda. Jag kunde lägga tiden på planeringen och på att följa koden, i stället för att skriva den.

Det svåraste var att hinna förstå all kod som skrevs, och att veta om AI hade rätt eller fel.

Vad AI gjorde i varje arbetspass står i [`docs/ai-logg.md`](../ai-logg.md).