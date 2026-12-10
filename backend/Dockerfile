# Dockerfile för API:t. Den beskriver hur imagen byggs, uppifrån och ner.
# Bygg från mappen backend:  docker build -t serviceloggen-api .
#
# Filen har två steg (ett "flerstegsbygge"):
# 1. "build" använder den stora imagen med kompilator och bygger API:t.
# 2. "final" använder den lilla imagen som bara kan köra ett färdigt API, och får bara de färdiga filerna.
# Källkoden och byggverktygen följer alltså inte med till imagen som körs i drift.

# ---------- Steg 1: bygg ----------
# FROM väljer vilken image steget utgår från. "AS build" ger steget ett namn som steg 2 kan hänvisa till.
# sdk:10.0 är Microsofts image med .NET 10 och alla byggverktyg.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

# Mappen inne i imagen där kommandona nedan körs. Den skapas om den inte finns.
WORKDIR /src

# Kopierar först bara projektfilerna (.csproj), där det står vilka NuGet-paket som behövs.
# Docker sparar resultatet av varje rad (ett "lager") och återanvänder det om inget som raden läser har ändrats.
# Paketen behöver därför bara laddas ner igen när en projektfil ändras, inte varje gång koden ändras.
COPY src/Serviceloggen.Domain/Serviceloggen.Domain.csproj src/Serviceloggen.Domain/
COPY src/Serviceloggen.Application/Serviceloggen.Application.csproj src/Serviceloggen.Application/
COPY src/Serviceloggen.Infrastructure/Serviceloggen.Infrastructure.csproj src/Serviceloggen.Infrastructure/
COPY src/Serviceloggen.Api/Serviceloggen.Api.csproj src/Serviceloggen.Api/

# Laddar ner paketen för Api-projektet och de projekt det hänvisar till.
# Testprojekten är inte med. De körs i CI, inte i imagen.
RUN dotnet restore src/Serviceloggen.Api/Serviceloggen.Api.csproj

# Kopierar resten av källkoden. Mapparna bin och obj hoppas över, se .dockerignore.
COPY src/ src/

# "publish" bygger API:t och samlar allt som behövs för att köra det i en mapp.
# Release är läget som används i drift. --no-restore: paketen är redan hämtade ovan.
RUN dotnet publish src/Serviceloggen.Api/Serviceloggen.Api.csproj --configuration Release --no-restore --output /app/publish

# ---------- Steg 2: kör ----------
# aspnet:10.0 innehåller bara det som krävs för att köra ett färdigt ASP.NET-program. Ingen kompilator.
# Imagen blir mycket mindre, och det finns färre verktyg för en angripare att använda.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

WORKDIR /app

# Hämtar de färdiga filerna från steg 1. Allt annat i steg 1 slängs.
COPY --from=build /app/publish .

# Kör programmet som en vanlig användare i stället för root (administratören i Linux).
# Om någon tar sig in i API:t kan de då göra mindre skada. APP_UID är en användare som Microsofts image har förberett.
USER $APP_UID

# Talar om att API:t lyssnar på port 8080, som är standard i Microsofts image.
# Raden öppnar ingen port. Den är dokumentation för den som startar containern.
EXPOSE 8080

# Kommandot som körs när containern startas.
# Inga hemligheter står i den här filen. Anslutningssträngen, JWT-nyckeln och testlösenordet
# skickas in som miljövariabler när containern startas.
ENTRYPOINT ["dotnet", "Serviceloggen.Api.dll"]
