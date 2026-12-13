import { getToken } from '../auth/tokenStorage.ts'

// Den gemensamma API-klienten. Alla anrop till backend går genom funktionen api() längst ner.
// Den gör tre saker åt vyerna, så att ingen vy behöver skriva det själv:
// 1. skickar med token i rubriken Authorization,
// 2. gör om data till och från JSON,
// 3. gör om felsvar till ett ApiError med ett meddelande som går att visa för användaren.

// Felet som api() kastar när något går snett. Det ärver från Error, JavaScripts vanliga feltyp,
// och lägger till statuskoden och eventuella fel per fält.
export class ApiError extends Error {
  // HTTP-statuskoden, t.ex. 401 eller 400. Värdet 0 betyder att servern inte gick att nå alls.
  status: number

  // Valideringsfel per fält från ett 400-svar, t.ex. { Password: ["Lösenord måste anges."] }.
  // Frågetecknet betyder att värdet kan saknas.
  fieldErrors?: Record<string, string[]>

  // Hela felsvaret från API:t, så som det kom. Här finns de egna fält som ett felsvar kan ha utöver
  // rubrik och text, t.ex. "existingIssue" i dubblettvarningen. Klienten tolkar dem inte.
  // Det gör den som vet vad anropet gällde. Tomt objekt om svaret inte hade något innehåll.
  // "unknown" betyder att TypeScript inte vet vad värdena är, så den som läser måste kontrollera dem först.
  body: Record<string, unknown>

  constructor(status: number, message: string, fieldErrors?: Record<string, string[]>, body: Record<string, unknown> = {}) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.fieldErrors = fieldErrors
    this.body = body
  }
}

// Formatet ProblemDetails, som API:t använder för felsvar. Alla fält kan saknas.
// Sista raden säger att svaret också kan ha andra fält, som vi inte känner till här.
type ProblemDetails = {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
  [extra: string]: unknown
}

// Valen för ett anrop. Utan method blir det GET.
type ApiOptions = {
  // PUT används för att rätta ett problem (US-1.8). DELETE används bara för passagerarmeddelanden, aldrig för problem.
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE'
  // Det som ska skickas. Görs om till JSON.
  body?: unknown
  // Sant för anrop till den publika delen av API:t. Då skickas ingen token med, även om någon är inloggad:
  // en token ska inte skickas dit den inte behövs.
  anonymous?: boolean
}

// Visas när servern inte svarar, oavsett om det beror på nätet eller på att API:t är nere.
const UNREACHABLE_MESSAGE = 'Det går inte att nå servern. Kontrollera uppkopplingen och försök igen.'

// Meddelanden som används när felsvaret saknar egen text.
// Ett 401 från API:ts JWT-kontroll har till exempel inget innehåll alls.
function defaultMessage(status: number): string {
  if (status === 401) return 'Du behöver logga in igen.'
  if (status === 403) return 'Du har inte behörighet att göra det här.'
  if (status === 404) return 'Det du letade efter finns inte.'

  // 502 till 504 kommer inte från API:t utan från något framför det (t.ex. proxyn) när API:t inte svarar.
  if (status >= 502 && status <= 504) return UNREACHABLE_MESSAGE
  return 'Något gick fel. Försök igen om en stund.'
}

// Gör om ett felsvar till ett ApiError. Försöker först läsa ProblemDetails,
// och faller tillbaka på ett standardmeddelande om svaret inte är JSON.
async function toApiError(response: Response): Promise<ApiError> {
  let problem: ProblemDetails = {}

  try {
    problem = (await response.json()) as ProblemDetails
  } catch {
    // Svaret hade inget innehåll, eller något annat än JSON. Då används standardmeddelandet.
  }

  // Vid valideringsfel är rubriken en allmän text på engelska. Då visar vi en svensk rad,
  // och vyn kan läsa de exakta felen per fält ur fieldErrors.
  const message = problem.errors
    ? 'Kontrollera fälten och försök igen.'
    : (problem.detail ?? problem.title ?? defaultMessage(response.status))

  return new ApiError(response.status, message, problem.errors, problem)
}

// Anropar API:t och lämnar svaret som ett objekt av typen T.
// <T> är en "generisk typ": den som anropar säger vilken form svaret har,
// t.ex. api<LoginResult>(...), och TypeScript kontrollerar sedan att svaret används rätt.
// "async" och "await" fungerar som i C#: funktionen väntar på svaret utan att låsa sidan.
export async function api<T>(path: string, options: ApiOptions = {}): Promise<T> {
  const headers: Record<string, string> = {}

  // Finns en token skickas den med. API:t läser den och vet då vem som anropar.
  const token = options.anonymous ? null : getToken()
  if (token) {
    headers.Authorization = `Bearer ${token}`
  }

  // Bara anrop som skickar något behöver tala om att innehållet är JSON.
  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json'
  }

  let response: Response

  try {
    // Adressen börjar alltid med /api. Under utveckling skickar Vites proxy anropet vidare till API:t.
    response = await fetch(`/api${path}`, {
      method: options.method ?? 'GET',
      headers,
      body: options.body === undefined ? undefined : JSON.stringify(options.body),
    })
  } catch {
    // fetch kastar bara när det inte gick att få något svar alls, t.ex. utan nät eller om API:t är nere.
    throw new ApiError(0, UNREACHABLE_MESSAGE)
  }

  // response.ok är sant för statuskoderna 200 till 299.
  if (!response.ok) {
    throw await toApiError(response)
  }

  // 204 betyder "det gick bra, men det finns inget att skicka tillbaka".
  if (response.status === 204) {
    return undefined as T
  }

  return (await response.json()) as T
}