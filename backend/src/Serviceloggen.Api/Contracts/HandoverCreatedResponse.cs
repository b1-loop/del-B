namespace Serviceloggen.Api.Contracts;

// Svaret när ett skift har lämnats över (US-2.1): id för den nya överlämningen.
// Det är en DTO, alltså bara det som ska ut ur API:t. Entiteten Handover skickas aldrig ut.
public record HandoverCreatedResponse(int Id);
