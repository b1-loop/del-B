namespace Serviceloggen.Application.Handovers;

// Det som skickas in när skiftledaren lämnar över sitt skift (US-2.1).
// Här finns bara kommentaren till nästa skift. Listan med problem finns medvetet inte med:
// API:t hämtar själv alla öppna problem på arbetsplatsen, så att inget kan väljas bort (KF-7).
// Vem som lämnar över kommer från token, vilket skift från adressen och tiden från servern.
public record HandOverRequest(string? Comment);
