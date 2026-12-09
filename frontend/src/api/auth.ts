import { api } from './client.ts'

// Anropen som gäller inloggning, och typerna för deras svar.
// Vyerna importerar härifrån och behöver inte känna till adresserna i API:t.

// Svaret från POST /api/auth/login. Fälten har samma namn som i API:ts LoginResult,
// eftersom ASP.NET skriver JSON med liten första bokstav (AccessToken blir accessToken).
// Typen finns för TypeScripts skull: skriver vi result.roll i stället för result.role säger den ifrån.
export type LoginResult = {
  accessToken: string
  expiresAt: string
  name: string
  role: Role
  // null för ruttansvarig och admin, som inte hör till en arbetsplats.
  workplaceId: number | null
}

// Rollerna som API:t känner till. Stavningen måste vara exakt som i backendens UserRole.
export type Role = 'Staff' | 'ShiftLeader' | 'RouteManager' | 'Admin'

// Rollernas namn på svenska, för visning. API:t använder de engelska namnen.
export const roleLabels: Record<Role, string> = {
  Staff: 'Personal',
  ShiftLeader: 'Skiftledare',
  RouteManager: 'Ruttansvarig',
  Admin: 'Admin',
}

// Loggar in mot API:t. Lämnar LoginResult om uppgifterna stämmer.
// Annars kastar api() ett ApiError, som den som anropar tar hand om.
export function login(employeeNumber: string, password: string): Promise<LoginResult> {
  return api<LoginResult>('/auth/login', {
    method: 'POST',
    body: { employeeNumber, password },
  })
}

// Svaret från GET /api/auth/me: vem som är inloggad, läst ur token av API:t.
export type CurrentUser = {
  id: number
  name: string
  role: Role
  // null för ruttansvarig och admin, som inte hör till en arbetsplats.
  workplaceId: number | null
}

// Frågar API:t vem den sparade token tillhör. Ger 401 (ett ApiError) om token saknas eller inte längre gäller.
export function getCurrentUser(): Promise<CurrentUser> {
  return api<CurrentUser>('/auth/me')
}
