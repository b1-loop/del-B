namespace Serviceloggen.Api.Contracts;

// Svaret när ett problem har loggats: det nya problemets id, så att appen kan visa eller länka till det.
// Klassen ligger i Api, eftersom den bara beskriver hur HTTP-svaret ser ut.
public record IssueCreatedResponse(int Id);
