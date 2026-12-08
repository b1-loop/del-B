namespace Serviceloggen.Domain.Entities;

// En rad i kopplingen mellan överlämningar och problem:
// "det här problemet var öppet och följde med den här överlämningen".
// En överlämning har många problem, och ett problem kan följa med i många överlämningar,
// så kopplingen behöver en egen tabell.
public class HandoverIssue
{
    // Överlämningen som raden hör till. Värdet sätts av EF Core när överlämningen sparas.
    public int HandoverId { get; private set; }

    // Problemet som följde med.
    public int IssueId { get; private set; }

    // "internal" betyder att bara Domain-projektet får skapa en rad.
    // Andra lager måste gå via Handover, som sätter listan en gång.
    internal HandoverIssue(int issueId)
    {
        IssueId = issueId;
    }
}
