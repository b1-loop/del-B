import { severityLabels } from '../api/issues.ts'
import type { IssueHistoryItem } from '../api/issues.ts'

// Det som stod före en rättning, som en lista med korta texter: "Plats: Hytt 7321", "Svårighetsgrad: Låg".
// Bara de fält som ändrades kommer med. API:t lämnar null för de andra (US-1.8, MB-7).
// För en händelse som inte är en rättning blir listan tom.
// Ordningen är densamma som i formuläret: kategori, plats, svårighetsgrad, beskrivning.
export function describePrevious(item: IssueHistoryItem): string[] {
  const parts: string[] = []

  if (item.previousCategoryName !== null) parts.push(`Kategori: ${item.previousCategoryName}`)
  if (item.previousLocation !== null) parts.push(`Plats: ${item.previousLocation}`)
  // Svårighetsgraden kommer som "Low", "Medium" eller "High" och visas på svenska.
  if (item.previousSeverity !== null) parts.push(`Svårighetsgrad: ${severityLabels[item.previousSeverity]}`)
  if (item.previousDescription !== null) parts.push(`Beskrivning: ${item.previousDescription}`)

  return parts
}
