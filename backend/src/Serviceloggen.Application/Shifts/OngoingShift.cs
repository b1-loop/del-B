namespace Serviceloggen.Application.Shifts;

// Skiftet som en skiftledare har just nu, så som vyn "Överlämning" behöver det (wireframe V5).
// Det här är en läsmodell: en färdig sammanställning för visning, utan regler, som aldrig sparas.
public record OngoingShift(
    // Skiftets id. Det är det här id:t som står i adressen när skiftet lämnas över.
    int Id,
    // Arbetsplatsen som skiftet bemannar.
    int WorkplaceId,
    // När skiftet började och slutar, i UTC.
    DateTime StartsAt,
    DateTime EndsAt,
    // Sant om skiftet redan har lämnats över. Ett skift kan bara lämnas över en gång (ER-diagrammet i Del A).
    bool IsHandedOver);
