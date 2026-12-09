import { createContext, useContext } from 'react'
import type { CurrentUser } from '../api/auth.ts'

// Inloggningsläget som delas med hela appen genom context.
// Context är som ett anslag i personalrummet: alla komponenter som behöver veta vem som är inloggad
// läser härifrån, i stället för att uppgiften skickas som props genom varje nivå.
// Filen innehåller bara typerna och hooken. Komponenten som håller i värdet ligger i AuthProvider.tsx.

// De fyra lägen som inloggningen kan vara i. Varje läge säger vilka uppgifter som finns,
// så TypeScript vet till exempel att "user" bara finns när status är "loggedIn".
export type AuthState =
  | { status: 'loading' } // appen frågar API:t vem den sparade token tillhör
  | { status: 'loggedOut' } // ingen är inloggad
  | { status: 'loggedIn'; user: CurrentUser } // någon är inloggad
  | { status: 'error'; message: string } // API:t gick inte att nå vid start

// Det som alla komponenter kommer åt: läget, och funktionerna som ändrar det.
export type AuthContextValue = {
  state: AuthState
  // Loggar in. Kastar ett ApiError om uppgifterna är fel, som inloggningsvyn visar.
  login: (employeeNumber: string, password: string) => Promise<void>
  logout: () => void
  // Försöker hämta användaren igen efter läget "error".
  retry: () => void
}

// Själva "anslagstavlan". Startvärdet är null och byts mot ett riktigt värde av AuthProvider.
export const AuthContext = createContext<AuthContextValue | null>(null)

// En egen hook: komponenter skriver "const { state, logout } = useAuth()" för att läsa inloggningsläget.
// Kontrollen gör att ett glömt <AuthProvider> ger ett tydligt fel i stället för ett obegripligt.
export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext)

  if (value === null) {
    throw new Error('useAuth måste användas inuti <AuthProvider>.')
  }

  return value
}