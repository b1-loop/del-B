namespace Serviceloggen.Api.Contracts;

// Svaret från GET /api/auth/me: vem som är inloggad, läst ur token (en DTO för utgående data).
// WorkplaceId saknas för ruttansvarig och admin.
public record CurrentUserResponse(int Id, string Name, string Role, int? WorkplaceId);