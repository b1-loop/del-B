import { useState } from 'react'
import type { FormEvent } from 'react'
import { login } from '../api/auth.ts'
import type { LoginResult } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'
import { saveToken } from '../auth/tokenStorage.ts'

// Det som komponenten tar emot utifrån ("props"). Här en enda sak:
// en funktion som anropas när inloggningen har lyckats, så att App kan byta vy.
type LoginPageProps = {
  onLoggedIn: (result: LoginResult) => void
}

// Inloggningsvyn (US-5.1): anställningsnummer, lösenord och knappen "Logga in".
// Vyn har tre lägen: vila, laddning (ett anrop pågår) och fel (ett meddelande visas).
export function LoginPage({ onLoggedIn }: LoginPageProps) {
  // useState låter komponenten komma ihåg ett värde mellan omritningarna.
  // Varje rad ger värdet och en funktion som ändrar det. När funktionen anropas ritas vyn om.
  const [employeeNumber, setEmployeeNumber] = useState('')
  const [password, setPassword] = useState('')

  // Sant medan vi väntar på svar från API:t.
  const [isLoading, setIsLoading] = useState(false)

  // Felet som ska visas, eller null om det inte finns något.
  const [error, setError] = useState<string | null>(null)

  // Sant om det senaste felet var ett nekat inloggningsförsök (401). Styr om raden om låsning visas.
  const [wasRejected, setWasRejected] = useState(false)

  // Körs när formuläret skickas, med knappen eller med Enter.
  async function handleSubmit(event: FormEvent) {
    // Webbläsaren vill annars ladda om hela sidan när ett formulär skickas. Det ska inte ske i en SPA.
    event.preventDefault()

    // Tomma fält stoppas här, så att vi inte gör ett anrop som ändå ger 400.
    // API:t kontrollerar samma sak. Kontrollen här är bara för att svaret ska komma direkt.
    if (employeeNumber.trim() === '' || password === '') {
      setError('Fyll i både anställningsnummer och lösenord.')
      setWasRejected(false)
      return
    }

    // Laddningsläge: det gamla felet tas bort och knappen låses, så att man inte kan skicka två gånger.
    setError(null)
    setWasRejected(false)
    setIsLoading(true)

    try {
      const result = await login(employeeNumber, password)

      // Token sparas, så att API-klienten skickar med den i alla anrop härefter.
      saveToken(result.accessToken)
      onLoggedIn(result)
    } catch (caught) {
      // Feltillstånd. Ett ApiError har redan ett meddelande som går att visa.
      // Vid fel uppgifter är det API:ts egen text: "Fel anställningsnummer eller lösenord" (US-5.1).
      if (caught instanceof ApiError) {
        setError(caught.message)
        setWasRejected(caught.status === 401)
      } else {
        setError('Något gick fel. Försök igen om en stund.')
      }

      setIsLoading(false)
    }
  }

  return (
    // noValidate stänger av webbläsarens egna felbubblor. Vi visar felen själva, på svenska.
    <form className="screen" onSubmit={handleSubmit} noValidate>
      <div className="sec">Logga in</div>

      {/* "value" och "onChange" kopplar fältet till state: det som står i fältet är alltid
          värdet i employeeNumber, och varje tangenttryck uppdaterar det. */}
      <label>
        Anställningsnummer
        <input
          value={employeeNumber}
          onChange={(event) => setEmployeeNumber(event.target.value)}
          autoComplete="username"
          inputMode="numeric"
          maxLength={20}
          disabled={isLoading}
        />
      </label>

      <label>
        Lösenord
        <input
          type="password"
          value={password}
          onChange={(event) => setPassword(event.target.value)}
          autoComplete="current-password"
          maxLength={200}
          disabled={isLoading}
        />
      </label>

      {/* Feltillståndet. "error && ..." betyder: rita bara det här om det finns ett fel.
          role="alert" gör att en skärmläsare läser upp texten direkt när den dyker upp. */}
      {error && (
        <div className="error" role="alert">
          {error}
          {/* Raden om låsning är densamma för alla konton och säger ingenting om just det här kontot.
              Därför avslöjar den inte om anställningsnumret finns (beslut 26, MB-6). */}
          {wasRejected && <small>Efter fem misslyckade försök låses kontot i 15 minuter.</small>}
        </div>
      )}

      {/* Laddningstillståndet: knappen är låst och texten visar att något pågår. */}
      <button className="btn" type="submit" disabled={isLoading}>
        {isLoading ? 'Loggar in…' : 'Logga in'}
      </button>
    </form>
  )
}