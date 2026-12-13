namespace Serviceloggen.Domain.Enums;

// Hur allvarligt ett problem är. Den som loggar väljer en av tre nivåer (S3),
// och problem med Hög visas överst i listan (S8).
// Nivåerna börjar på 1 med flit. Ett tal som aldrig har fått ett värde är 0 i C#,
// och 0 är ingen giltig nivå. Då går det inte att få en svårighetsgrad av misstag genom att utelämna den.
public enum IssueSeverity
{
    // Låg: stör lite, kan vänta.
    Low = 1,

    // Medel: bör åtgärdas, men hindrar ingen.
    Medium = 2,

    // Hög: påverkar passagerare eller arbetet tydligt och ska ses först.
    High = 3
}
