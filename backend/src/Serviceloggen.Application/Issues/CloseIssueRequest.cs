using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Application.Issues;

// Det som skickas in när skiftledaren stänger ett problem (US-1.6).
// Status: Resolved (Åtgärdad) eller CannotBeResolvedOnBoard (Kan inte åtgärdas ombord).
// Comment: vad som gjordes. Den krävs (KF-5).
// Version: versionen av problemet som användaren tittade på. Har problemet en annan version nu
// har någon ändrat det under tiden, och då nekas stängningen med 409.
// Alla fält är nullable, så att ett ofullständigt anrop kommer fram till reglerna och får ett begripligt svar.
// Vem som stänger kommer från token och tiden från servern.
public record CloseIssueRequest(IssueStatus? Status, string? Comment, int? Version);
