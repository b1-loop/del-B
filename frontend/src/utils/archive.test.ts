import { describe, expect, it } from 'vitest'
import { archiveSearchPath } from './archive.ts'

// Tester för archiveSearchPath, som bygger länken från ett återkommande problem till arkivet (US-3.1).

describe('archiveSearchPath', () => {
  it('bygger adressen till arbetsplatsens arkiv med platsen som söktext', () => {
    expect(archiveSearchPath(1, 'Hytt 7312')).toBe('/arbetsplatser/1/arkiv?q=Hytt+7312')
  })

  // Hjälpfunktion: läser tillbaka söktexten ur en adress, på samma sätt som arkivsidan gör.
  const readQuery = (path: string) => new URLSearchParams(path.split('?')[1]).get('q')

  it.each(['Butik & café', 'Skylt 50% rabatt', 'Trappa Östra', 'Fil 3 #2', 'a=b?c'])(
    'tecknen i "%s" kommer fram oförändrade',
    (location) => {
      expect(readQuery(archiveSearchPath(7, location))).toBe(location)
    },
  )

  it('låter inte ett &-tecken i platsen lägga till en egen parameter', () => {
    const params = new URLSearchParams(archiveSearchPath(1, 'x&period=all').split('?')[1])

    expect(params.get('period')).toBeNull()
  })
})
