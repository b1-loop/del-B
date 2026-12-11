import type { Role } from './auth.ts'
import { api } from './client.ts'

// Anropen som bara admin får göra (#49 och #85), och typerna för deras svar.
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

// En arbetsplats som går att välja när en användare läggs in.
export type AdminWorkplace = {
  id: number
  name: string
  type: 'Ship' | 'Terminal'
}

// En användare så som admin ser den. Här finns inget lösenord: API:t skickar aldrig något i listan.
export type AdminUser = {
  id: number
  employeeNumber: string
  name: string
  role: Role
  // null för ruttansvarig och admin, som inte hör till en arbetsplats.
  workplaceName: string | null
}

// Svaret när en användare har lagts in. Det här är enda gången lösenordet kommer från API:t.
export type CreatedUser = {
  user: AdminUser
  password: string
}

// Hämtar arbetsplatserna. Ger 403 (ett ApiError) för alla andra än admin.
export function getAdminWorkplaces(): Promise<AdminWorkplace[]> {
  return api<AdminWorkplace[]>('/admin/workplaces')
}

// Hämtar alla användare, i ordning efter anställningsnummer. Ger 403 för alla andra än admin.
export function getAdminUsers(): Promise<AdminUser[]> {
  return api<AdminUser[]>('/admin/users')
}

// Lägger in en användare. Här skickas inget lösenord: API:t slumpar det och svarar med det.
// Rollen och arbetsplatsen är null om inget är valt, och API:t svarar då med vad som saknas.
// Ger 400 (ett ApiError) om något saknas eller inte går ihop, 409 om anställningsnumret redan finns,
// och 403 för alla andra än admin.
export function createUser(employeeNumber: string, name: string, role: string | null, workplaceId: number | null): Promise<CreatedUser> {
  return api<CreatedUser>('/admin/users', { method: 'POST', body: { employeeNumber, name, role, workplaceId } })
}
