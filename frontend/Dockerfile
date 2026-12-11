# Dockerfile för frontend. Bygg från mappen frontend:  docker build -t serviceloggen-web .
#
# Två steg, som i API:ts Dockerfile:
# 1. "build" använder Node för att bygga appen till vanliga filer (HTML, JavaScript, CSS).
# 2. "final" använder webbservern nginx, som delar ut filerna.
# Node, node_modules och källkoden följer inte med till imagen som körs i drift.

# ---------- Steg 1: bygg ----------
# Node 24, samma huvudversion som lokalt och i CI. "slim" är en mindre variant utan extra verktyg.
FROM node:24-slim AS build

WORKDIR /app

# Kopierar först bara filerna som säger vilka paket som behövs, av samma skäl som i API:ts Dockerfile:
# paketen laddas bara ner igen när de här två filerna ändras.
COPY package.json package-lock.json ./

# "npm ci" installerar exakt de versioner som står i package-lock.json. Samma kommando som i CI.
RUN npm ci

# Kopierar resten av frontend. node_modules och dist från datorn hoppas över, se .dockerignore.
COPY . .

# Kör TypeScripts typkontroll och bygger appen till mappen dist.
RUN npm run build

# ---------- Steg 2: kör ----------
# nginx är en liten och snabb webbserver. "stable" är den stabila utgåvan, "alpine" en mycket liten Linux.
FROM nginx:stable-alpine AS final

# Mallen för nginx inställningar. Imagen gör om filer i mappen templates till riktiga
# inställningsfiler när containern startas, och fyller då i miljövariablerna.
COPY nginx/default.conf.template /etc/nginx/templates/default.conf.template

# Hämtar det färdiga bygget från steg 1 till mappen som nginx delar ut.
COPY --from=build /app/dist /usr/share/nginx/html

# Standardvärde för adressen till API:t: tjänsten "api" på port 8080, som den heter i docker compose.
# I drift sätts ett annat värde som miljövariabel. Adressen är ingen hemlighet.
ENV API_URL=http://api:8080

# Standardvärde för den delade nyckeln mot API:t: tom, vilket betyder att ingen nyckel skickas.
# Variabeln måste finnas även när den är tom. Annars byts ${PROXY_KEY} i nginx-mallen inte ut, och nginx startar inte.
# I drift sätts det riktiga värdet som miljövariabel hos Render. Det står aldrig här.
ENV PROXY_KEY=""

# Dokumenterar att nginx lyssnar på port 80.
EXPOSE 80

# Ingen ENTRYPOINT behövs. nginx-imagen har redan ett startkommando.
