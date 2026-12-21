namespace DormHub.Domain.Entities;

/// <summary>
/// One line of a contract's history: what happened, who did it and when.
/// Lines are only added, never changed or deleted.
/// </summary>
public class ContractHistory
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ContractId { get; private set; }
    public Contract? Contract { get; private set; }
    public ContractAction Action { get; private set; }

    /// <summary>End date before a renewal; null for every other action.</summary>
    public DateOnly? OldEndDate { get; private set; }

    /// <summary>End date of the contract right after the action.</summary>
    public DateOnly EndDate { get; private set; }

    /// <summary>Termination reason, when there is one.</summary>
    public string? Note { get; private set; }

    /// <summary>Account that did it; null when the system did (seed data, expiry job).</summary>
    public Guid? PerformedBy { get; private set; }
    public DateTime OccurredAtUtc { get; private set; }

    private ContractHistory() { }

    public ContractHistory(Contract contract, ContractAction action, Guid? performedBy, DateTime occurredAtUtc,
        DateOnly? oldEndDate = null, string? note = null)
    {
        ContractId = contract.Id;
        Action = action;
        OldEndDate = oldEndDate;
        EndDate = contract.EndDate;
        Note = note ?? contract.TerminationReason;
        PerformedBy = performedBy;
        OccurredAtUtc = occurredAtUtc;
    }
}
