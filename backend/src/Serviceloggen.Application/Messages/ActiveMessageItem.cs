namespace Serviceloggen.Application.Messages;

// Ett aktivt meddelande så som skiftledaren ser det i vyn "Meddelande" (US-4.3).
// Till skillnad från PublicMessage har den id-numret, eftersom skiftledaren ska kunna peka ut
// vilket meddelande som ska tas bort, och tiden som meddelandet visas till.
// Den här modellen lämnas bara ut till inloggade skiftledare på avgångens fartyg, aldrig till passagerarsidan.
public record ActiveMessageItem(int Id, string Text, DateTime SentAt, DateTime VisibleUntil);