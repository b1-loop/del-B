using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Issues;

// Det som skickas in när någon rättar ett problem (US-1.8): PUT /api/issues/{id}.
// Anropet har alltid alla fyra fälten, också de som inte ändrades. Formuläret är ifyllt med det som står,
// och användaren ändrar det som var fel. Vilka fält som faktiskt ändrades räknar Issue ut.
// Version: versionen av problemet som användaren tittade på. Har problemet en annan version nu
// har någon ändrat det under tiden, och då nekas rättningen med 409 (UC-9, flöde 4c).
// Alla fält är nullable, så att ett ofullständigt anrop kommer fram till reglerna och får ett begripligt svar.
// Vem som rättar kommer från token och tiden från servern, aldrig från anropet.
public record CorrectIssueRequest(int? CategoryId, string? Location, string? Description, IssueSeverity? Severity, int? Version);
