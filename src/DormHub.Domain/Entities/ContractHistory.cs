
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

    public DateOnly? OldEndDate { get; private set; }

    public DateOnly EndDate { get; private set; }

    /// <summary>Termination or rejection reason, when available.</summary>
    public string? Note { get; private set; }

    public Guid? PerformedBy { get; private set; }

    public DateTime OccurredAtUtc { get; private set; }

    private ContractHistory() { }

    public ContractHistory(
        Contract contract,
        ContractAction action,
        Guid? performedBy,
        DateTime occurredAtUtc,
        DateOnly? oldEndDate = null,
        string? note = null)
    {
        ContractId = contract.Id;
        Action = action;
        OldEndDate = oldEndDate;
        EndDate = contract.EndDate;

        Note = note ?? (action is ContractAction.StudentRejected or ContractAction.StaffCancelled
            ? contract.RejectionReason
            : contract.TerminationReason);

        PerformedBy = performedBy;
        OccurredAtUtc = occurredAtUtc;
    }
}
