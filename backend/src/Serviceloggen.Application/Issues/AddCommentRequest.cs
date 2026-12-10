namespace Serviceloggen.Application.Issues;

// Det som skickas in när någon kommenterar ett problem (US-1.5).
// Här finns bara texten. Vem som kommenterar kommer från token och tiden från servern,
// så ingen kan skriva en kommentar i någon annans namn eller med en annan tid.
// "string?" gör att ett anrop utan text kommer fram till regeln i Issue, som svarar med ett begripligt fel.
public record AddCommentRequest(string? Comment);
