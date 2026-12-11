import { api } from './client.ts'

// Anropen som bara admin får göra (#49), och typerna för deras svar.
// Typerna speglar backendens AdminShip, AdminDeparture och CreateDepartureRequest. Ändras de där ska de ändras här.

// Ett fartyg som går att välja när en avgång läggs in.
export type AdminShip = {
  id: number
  name: string
  routeId: number
  routeName: string
}

// En avgång så som admin ser den. Tiderna är text i UTC.
export type AdminDeparture = {
  id: number
  shipName: string
  routeName: string
  departsAt: string
  arrivesAt: string
  // Koden i adressen till avgångens passagerarsida, /resa/{kod}.
  publicCode: string
}

// Hämtar fartygen. Ger 403 (ett ApiError) för alla andra än admin.
export function getAdminShips(): Promise<AdminShip[]> {
  return api<AdminShip[]>('/admin/ships')
}

// Hämtar alla fartygs pågående och kommande avgångar, tidigast först. Ger 403 för alla andra än admin.
export function getAdminDepartures(): Promise<AdminDeparture[]> {
  return api<AdminDeparture[]>('/admin/departures')
}

// Lägger in en avgång. Tiderna ska vara text i UTC, eller null om fältet är tomt.
// Formuläret kontrollerar ingenting själv: API:t svarar med vad som är fel.
// Ger 400 (ett ApiError) om något saknas eller inte går ihop, 409 om fartyget redan har en avgång under tiden,
// och 403 för alla andra än admin.
export function createDeparture(shipId: number | null, departsAt: string | null, arrivesAt: string | null): Promise<AdminDeparture> {
  return api<AdminDeparture>('/admin/departures', { method: 'POST', body: { shipId, departsAt, arrivesAt } })
}