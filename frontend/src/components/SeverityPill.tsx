import { severityLabels } from '../api/issues.ts'
import type { IssueSeverity } from '../api/issues.ts'

// Märket som visar ett problems svårighetsgrad: Låg, Medel eller Hög (US-1.4, S3).
// Listan över öppna problem, problemets sida och överlämningen använder samma komponent,
// så att märket ser likadant ut överallt.
export function SeverityPill({ severity }: { severity: IssueSeverity }) {
  // Klassen "severity-High" osv. ger märket rätt utseende i index.css.
  return (
    <span className={`pill severity-${severity}`}>
      {/* Hög får en pil framför ordet, så att nivån inte bara skiljs med färg.
          Pilen är dekoration. aria-hidden gör att en skärmläsare bara läser ordet "Hög". */}
      {severity === 'High' && <span aria-hidden="true">▲ </span>}
      {severityLabels[severity]}
    </span>
  )
}
