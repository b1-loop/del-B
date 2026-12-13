using Serviceloggen.Domain.Enums;

namespace Serviceloggen.Domain.Entities;

// En rad i ett problems historik: vem som gjorde vad och när.
// En händelse ändras aldrig efter att den har skapats. Klassen har därför inga metoder
// som ändrar något, och det är så historiken skyddas mot att skrivas om (MB-2).
public class IssueEvent
{
    // Databasens nyckel.
    public int Id { get; private set; }

    // Problemet som händelsen hör till. Värdet sätts av EF Core när händelsen sparas.
    public int IssueId { get; private set; }

    // Användaren som gjorde händelsen.
    public int UserId { get; private set; }

    // Skapad, Kommentar, Stängd eller Rättad.
    public IssueEventType Type { get; private set; }

    // Statusen som problemet fick genom händelsen. Saknas för en vanlig kommentar,
    // eftersom en kommentar inte ändrar statusen.
    public IssueStatus? ToStatus { get; private set; }

    // Kommentaren som hör till händelsen. Saknas när problemet skapas.
    public string? Comment { get; private set; }

    // När händelsen inträffade, i UTC.
    public DateTime At { get; private set; }

    // Det som stod förut, när händelsen är en rättning (US-1.8, MB-7).
    // Bara de fält som ändrades har ett värde. De andra är null, liksom alla fyra för andra sorters händelser.
    // Frågetecknet efter typen betyder "får vara tom" (null).
    public int? PreviousCategoryId { get; private set; }
    public string? PreviousLocation { get; private set; }
    public IssueSeverity? PreviousSeverity { get; private set; }
    public string? PreviousDescription { get; private set; }

    // "internal" betyder att bara kod i Domain-projektet får skapa en händelse.
    // Andra lager måste gå via metoderna på Issue, där reglerna kontrolleras.
    internal IssueEvent(int userId, IssueEventType type, IssueStatus? toStatus, string? comment, DateTime at)
    {
        UserId = userId;
        Type = type;
        ToStatus = toStatus;
        Comment = comment;
        At = at;
    }

    // Skapar händelsen för en rättning, med det som stod förut i de fält som ändrades.
    // Det är en "fabriksmetod": en statisk metod som bygger objektet åt den som anropar.
    // Den finns för att en rättning har andra uppgifter än en kommentar eller en stängning.
    internal static IssueEvent Correction(
        int userId,
        DateTime at,
        int? previousCategoryId,
        string? previousLocation,
        IssueSeverity? previousSeverity,
        string? previousDescription)
    {
        // En rättning ändrar inte statusen och har ingen kommentar.
        return new IssueEvent(userId, IssueEventType.Corrected, toStatus: null, comment: null, at)
        {
            PreviousCategoryId = previousCategoryId,
            PreviousLocation = previousLocation,
            PreviousSeverity = previousSeverity,
            PreviousDescription = previousDescription,
        };
    }
}
