// Adressen till arkivet för en arbetsplats, med en sökning ifylld (US-3.1, tredje kriteriet).
// Detaljsidan för ett återkommande problem länkar hit med problemets plats som söktext,
// så att de tidigare problemen på samma plats visas direkt.
// Exempel: archiveSearchPath(1, 'Hytt 7312') ger "/arbetsplatser/1/arkiv?q=Hytt+7312".
export function archiveSearchPath(workplaceId: number, query: string): string {
  // URLSearchParams gör om tecken som mellanslag, &, % och Ö så att de kan stå i en adress.
  // Utan det hade en plats som "Butik & café" delat adressen i två delar vid &-tecknet.
  const params = new URLSearchParams({ q: query })

  return `/arbetsplatser/${workplaceId}/arkiv?${params.toString()}`
}
