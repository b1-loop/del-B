// Avgör vad rutan om väntande överlämningar på skiftledarens startsida ska säga.
// Funktionen är "ren": den får en lista och lämnar ett svar, utan att hämta eller rita något.
// Därför går den att testa utan webbläsare. Komponenten PendingHandoverNotice ritar svaret.

// De tre saker rutan kan säga:
// - 'none': inget väntar, och rutan ritas inte alls.
// - 'pending': något väntar på kvittering (US-2.2).
// - 'reminder': något har väntat i över 30 minuter utan kvittering (US-2.3).
export type HandoverNotice =
  | { kind: 'none' }
  | { kind: 'pending'; text: string }
  | { kind: 'reminder'; text: string }

// Tar emot överlämningarna som väntar på mig. Det enda som spelar roll här är om de är försenade.
// Om en överlämning är försenad avgör API:t (fältet isOverdue), inte appen: telefonens klocka kan gå fel.
export function handoverNotice(pending: { isOverdue: boolean }[]): HandoverNotice {
  if (pending.length === 0) {
    return { kind: 'none' }
  }

  const overdue = pending.filter((handover) => handover.isOverdue).length

  // Påminnelsen går före. Den räknar bara de försenade, eftersom det är dem den handlar om.
  if (overdue > 0) {
    return {
      kind: 'reminder',
      text:
        overdue === 1
          ? 'Påminnelse: en överlämning har väntat på din kvittering i över 30 minuter.'
          : `Påminnelse: ${overdue} överlämningar har väntat på din kvittering i över 30 minuter.`,
    }
  }

  return {
    kind: 'pending',
    text: pending.length === 1 ? 'Du har en överlämning att kvittera.' : `Du har ${pending.length} överlämningar att kvittera.`,
  }
}
