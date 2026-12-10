import type { WorkplaceOverview } from '../api/workplaces.ts'
import { formatTime } from './time.ts'

// Raden under arbetsplatsens namn. För ett fartyg: rutten och om det är ute eller i hamn.
// För en terminal: bara rutten, eftersom en terminal inte har några avgångar (US-1.7).
// Funktionen ligger här eftersom både listan över öppna problem och formuläret "Logga problem" visar raden.
export function describeWorkplace(workplace: WorkplaceOverview): string {
  if (workplace.type === 'Terminal') {
    return workplace.routeName
  }

  return workplace.ongoingDeparture
    ? `${workplace.routeName} · avgick ${formatTime(workplace.ongoingDeparture.departsAt)}`
    : `${workplace.routeName} · i hamn`
}
