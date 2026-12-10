// Små räknefunktioner för mönstervyn och dess ingång (US-3.2). De ligger här och inte i sidan,
// så att de går att prova var för sig utan att rita något.

// Hur bred en stapel ska vara, i procent av den längsta stapeln. Den största kategorin får 100.
// En kategori som finns med får aldrig mindre än 4, så att även en liten stapel syns.
export function barPercent(count: number, max: number): number {
  // Skydd mot division med noll, om listan skulle vara tom eller bara innehålla nollor.
  if (max <= 0 || count <= 0) {
    return 0
  }

  return Math.max(4, Math.round((count / max) * 100))
}

// En rutt som den ruttansvariga har: id till adressen och namn till knappen.
export type ManagedRoute = {
  id: number
  name: string
}

// Rutterna som en lista med arbetsplatser tillsammans ligger på, var och en bara en gång,
// i den ordning de först dyker upp. Ruttansvarigs startsida ritar en knapp "Mönster" per rutt.
export function distinctRoutes(workplaces: { routeId: number; routeName: string }[]): ManagedRoute[] {
  const routes: ManagedRoute[] = []

  for (const workplace of workplaces) {
    // "some" svarar sant om någon i listan uppfyller villkoret. Finns rutten redan läggs den inte till igen.
    if (!routes.some((route) => route.id === workplace.routeId)) {
      routes.push({ id: workplace.routeId, name: workplace.routeName })
    }
  }

  return routes
}
