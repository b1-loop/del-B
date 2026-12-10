import { api } from './client.ts'

// En kategori i formuläret "Logga problem". Speglar backendens CategoryItem.
export type Category = {
  // Skickas tillbaka till API:t när problemet sparas.
  id: number
  // Det användaren ser i listan, t.ex. "Hytt".
  name: string
}

// Hämtar kategorierna i den ordning de ska visas. Alla inloggade får läsa dem.
// Listan innehåller aldrig någon kategori för säkerhet. Det ser API:t till, inte den här koden (US-1.2).
export function getCategories(): Promise<Category[]> {
  return api<Category[]>('/categories')
}
