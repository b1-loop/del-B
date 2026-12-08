namespace Serviceloggen.Domain.Enums;

// Rollerna i systemet. Rollen avgör vad en användare får göra,
// enligt behörighetsmatrisen i Del A (06-teknisk-plan.md).
public enum UserRole
{
    // Personal: loggar och kommenterar problem på sin egen arbetsplats.
    Staff,

    // Skiftledare: som personal, och får dessutom stänga problem och lämna över skift (KF-1).
    ShiftLeader,

    // Ruttansvarig: läser allt på sina rutter men ändrar ingenting.
    RouteManager,

    // Admin: lägger in avgångar och användare. Ser inga problem.
    Admin
}
