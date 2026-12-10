import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { getToken } from '../auth/tokenStorage.ts'
import { api, ApiError } from './client.ts'

// Tester för api(), funktionen som alla anrop till backend går genom.
// Inget riktigt API anropas. Två saker byts ut mot låtsasversioner ("mockar"):
//
// 1. Modulen tokenStorage. Den läser ur sessionStorage, som bara finns i en webbläsare och inte i Node,
//    där testerna körs. vi.mock byter ut hela modulen, så att getToken blir en låtsasfunktion
//    som varje test kan bestämma svaret för.
vi.mock('../auth/tokenStorage.ts', () => ({ getToken: vi.fn() }))

// 2. Webbläsarens fetch. vi.fn() skapar en låtsasfunktion som svarar det testet bestämmer
//    och som kommer ihåg hur den blev anropad. Det är samma idé som låtsasrepositoryna i backendens enhetstester.
const fetchMock = vi.fn()

// beforeEach körs före varje test och afterEach efter, så att inget test ärver något från det förra.
beforeEach(() => {
  // stubGlobal sätter låtsasfunktionen på platsen där koden letar efter fetch.
  vi.stubGlobal('fetch', fetchMock)

  // Utgångsläget är att ingen är inloggad.
  vi.mocked(getToken).mockReturnValue(null)
})

afterEach(() => {
  // Lämnar tillbaka den riktiga fetch och glömmer vad låtsasfunktionerna har blivit anropade med.
  vi.unstubAllGlobals()
  vi.resetAllMocks()
})

// Hjälpfunktion: ett svar från API:t med en statuskod och ett innehåll i JSON.
function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

// Hjälpfunktion: kör ett anrop som väntas misslyckas och lämnar tillbaka felet, så att testet kan undersöka det.
async function failingCall(path: string): Promise<ApiError> {
  const caught: unknown = await api(path).then(
    () => new Error('Anropet lyckades, men testet väntade sig ett fel.'),
    (error: unknown) => error,
  )

  // Kontrollerar att felet är ett ApiError och inget annat, innan testet läser dess fält.
  expect(caught).toBeInstanceOf(ApiError)
  return caught as ApiError
}

describe('api: anropet som skickas', () => {
  it('lägger /api framför adressen, använder GET och lämnar tillbaka svaret som ett objekt', async () => {
    fetchMock.mockResolvedValue(jsonResponse(200, { id: 2, name: 'M/S Nordvåg' }))

    const result = await api<{ id: number; name: string }>('/workplaces/2')

    expect(result).toEqual({ id: 2, name: 'M/S Nordvåg' })
    expect(fetchMock).toHaveBeenCalledWith('/api/workplaces/2', { method: 'GET', headers: {}, body: undefined })
  })

  it('skickar med token i rubriken Authorization när någon är inloggad', async () => {
    vi.mocked(getToken).mockReturnValue('min-token')
    fetchMock.mockResolvedValue(jsonResponse(200, []))

    await api('/me/workplaces')

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/me/workplaces',
      expect.objectContaining({ headers: { Authorization: 'Bearer min-token' } }),
    )
  })

  it('skickar ingen Authorization när ingen är inloggad', async () => {
    fetchMock.mockResolvedValue(jsonResponse(200, []))

    await api('/categories')

    expect(fetchMock).toHaveBeenCalledWith('/api/categories', expect.objectContaining({ headers: {} }))
  })

  it('gör om det som skickas till JSON och talar om att det är JSON', async () => {
    fetchMock.mockResolvedValue(jsonResponse(201, { id: 7 }))

    const result = await api<{ id: number }>('/shifts/40/handover', { method: 'POST', body: { comment: 'Tekniker kommer 06:00' } })

    expect(result).toEqual({ id: 7 })
    expect(fetchMock).toHaveBeenCalledWith('/api/shifts/40/handover', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: '{"comment":"Tekniker kommer 06:00"}',
    })
  })
})

describe('api: lyckade svar', () => {
  it('lämnar tillbaka undefined för 204, som inte har något innehåll', async () => {
    // Ett svar med status 204 får inte ha något innehåll alls, därför null.
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }))

    const result = await api<void>('/handovers/7/acknowledge', { method: 'POST' })

    expect(result).toBeUndefined()
  })
})

describe('api: felsvar', () => {
  it('använder texten i "detail" från ProblemDetails som felmeddelande', async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(403, { title: 'Åtkomst nekad', detail: 'Bara skiftledare kan lämna över och kvittera skift.' }),
    )

    const error = await failingCall('/handovers/pending')

    expect(error.status).toBe(403)
    expect(error.message).toBe('Bara skiftledare kan lämna över och kvittera skift.')
    expect(error.fieldErrors).toBeUndefined()
  })

  it('använder rubriken när svaret saknar "detail"', async () => {
    fetchMock.mockResolvedValue(jsonResponse(409, { title: 'Problemet har ändrats' }))

    const error = await failingCall('/issues/1/close')

    expect(error.status).toBe(409)
    expect(error.message).toBe('Problemet har ändrats')
  })

  it('lämnar felen per fält vid ett valideringsfel, med en svensk rad som meddelande', async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(400, {
        title: 'Formuläret är inte komplett',
        detail: 'Rätta fälten och försök igen.',
        errors: { location: ['Plats måste anges.'], description: ['Beskrivning måste anges.'] },
      }),
    )

    const error = await failingCall('/workplaces/2/issues')

    expect(error.status).toBe(400)
    expect(error.message).toBe('Kontrollera fälten och försök igen.')
    expect(error.fieldErrors).toEqual({ location: ['Plats måste anges.'], description: ['Beskrivning måste anges.'] })
  })

  it('lämnar hela felsvaret i body, så att egna fält som existingIssue inte tappas bort', async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(409, {
        title: 'Problemet är redan loggat',
        detail: 'Det finns redan ett öppet problem på den här platsen.',
        existingIssue: { id: 12, location: 'Hytt 7312' },
      }),
    )

    const error = await failingCall('/workplaces/2/issues')

    expect(error.message).toBe('Det finns redan ett öppet problem på den här platsen.')
    expect(error.body.existingIssue).toEqual({ id: 12, location: 'Hytt 7312' })
  })

  it('har ett tomt body när felsvaret saknar innehåll', async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 401 }))

    const error = await failingCall('/issues/1')

    expect(error.body).toEqual({})
  })

  // it.each kör samma test en gång per rad i listan. Det motsvarar [Theory] med [InlineData] i xUnit.
  // De här svaren har inget innehåll, t.ex. ett 401 från API:ts kontroll av token, och får då en färdig text.
  it.each([
    [401, 'Du behöver logga in igen.'],
    [403, 'Du har inte behörighet att göra det här.'],
    [404, 'Det du letade efter finns inte.'],
    [500, 'Något gick fel. Försök igen om en stund.'],
    [503, 'Det går inte att nå servern. Kontrollera uppkopplingen och försök igen.'],
  ])('ger ett färdigt meddelande för %i utan innehåll', async (status, message) => {
    fetchMock.mockResolvedValue(new Response(null, { status }))

    const error = await failingCall('/issues/1')

    expect(error.status).toBe(status)
    expect(error.message).toBe(message)
  })

  it('faller tillbaka på det färdiga meddelandet när felsvaret inte är JSON', async () => {
    // Så kan det se ut när något framför API:t svarar, t.ex. en proxy med en felsida i HTML.
    fetchMock.mockResolvedValue(new Response('<html>Bad Gateway</html>', { status: 502 }))

    const error = await failingCall('/issues/1')

    expect(error.status).toBe(502)
    expect(error.message).toBe('Det går inte att nå servern. Kontrollera uppkopplingen och försök igen.')
  })

  it('ger status 0 och ett begripligt meddelande när servern inte går att nå alls', async () => {
    // fetch kastar ett fel i stället för att svara när det inte finns någon förbindelse.
    fetchMock.mockRejectedValue(new TypeError('Failed to fetch'))

    const error = await failingCall('/issues/1')

    expect(error.status).toBe(0)
    expect(error.message).toBe('Det går inte att nå servern. Kontrollera uppkopplingen och försök igen.')
  })
})
