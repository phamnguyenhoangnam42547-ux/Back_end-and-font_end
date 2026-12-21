using DormHub.Domain.Common;

namespace DormHub.Domain.Entities;

public class Contract
{
    public const int MinimumDurationDays = 30;
    public const int MinTerminationReasonLength = 5;
    public const int MaxTerminationReasonLength = 300;
    private const int VietnamUtcOffsetHours = 7;

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Number printed on the paper contract, for example HD-2026-0001.</summary>
    public string ContractNumber { get; private set; } = string.Empty;
    public DateOnly SignedOn { get; private set; }

    /// <summary>Room fee agreed when signing; later price changes of the room do not alter it.</summary>
    public decimal MonthlyPrice { get; private set; }
    public Guid StudentId { get; private set; }
    public Student? Student { get; private set; }
    public Guid RoomId { get; private set; }
    public Room? Room { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public ContractStatus Status { get; private set; } = ContractStatus.Active;
    public DateOnly? TerminatedOn { get; private set; }
    public string? TerminationReason { get; private set; }

    private Contract() { }

    public static Contract Create(Guid studentId, Guid roomId, DateOnly start, DateOnly end, DateOnly today,
        string contractNumber, decimal monthlyPrice)
    {
        if (end <= start)
            throw new BusinessRuleException("Contract end date must be after the start date.");
        if (end.DayNumber - start.DayNumber < MinimumDurationDays)
            throw new BusinessRuleException($"Contract must last at least {MinimumDurationDays} days.");
        if (end < today)
            throw new BusinessRuleException("Contract end date is already in the past.");

        if (string.IsNullOrWhiteSpace(contractNumber))
            throw new BusinessRuleException("Contract number is required.");
        if (monthlyPrice < 0)
            throw new BusinessRuleException("Contract price cannot be negative.");

        return new Contract
        {
            ContractNumber = contractNumber,
            SignedOn = today,
            MonthlyPrice = monthlyPrice,
            StudentId = studentId,
            RoomId = roomId,
            StartDate = start,
            EndDate = end
        };
    }

    public static string NumberPrefix(int year) => $"HD-{year}-";

    /// <summary>Builds the contract number, for example (2026, 1) gives HD-2026-0001.</summary>
    public static string FormatNumber(int year, int sequence) => $"{NumberPrefix(year)}{sequence:0000}";

    /// <summary>Length in whole months, or null when the period is not an exact number of months.</summary>
    public static int? WholeMonths(DateOnly start, DateOnly end)
    {
        var months = (end.Year - start.Year) * 12 + end.Month - start.Month;
        return months > 0 && start.AddMonths(months) == end ? months : null;
    }

    public bool IsInEffectOn(DateOnly date) =>
        Status == ContractStatus.Active && date >= StartDate && date <= EndDate;

    public void Terminate(DateOnly today, string? reason = null)
    {
        if (Status != ContractStatus.Active)
            throw new BusinessRuleException("Only an active contract can be terminated.");
        var cleaned = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (cleaned?.Length is < MinTerminationReasonLength or > MaxTerminationReasonLength)
            throw new BusinessRuleException(
                $"Termination reason must be {MinTerminationReasonLength} to {MaxTerminationReasonLength} characters.");

        Status = ContractStatus.Terminated;
        TerminatedOn = today;
        TerminationReason = cleaned;
    }

    /// <summary>
    /// Extends the contract. A contract whose end date has passed cannot be renewed,
    /// because its bed may already belong to someone else; the student applies again.
    /// </summary>
    public void Renew(DateOnly newEndDate, DateOnly today)
    {
        if (Status != ContractStatus.Active)
            throw new BusinessRuleException("Only an active contract can be renewed.");
        if (EndDate < today)
            throw new BusinessRuleException("This contract has already ended; the student must submit a new application.");
        if (newEndDate <= EndDate)
            throw new BusinessRuleException("New end date must be later than the current end date.");
        EndDate = newEndDate;
    }

    public void MarkExpired()
    {
        if (Status == ContractStatus.Active)
            Status = ContractStatus.Expired;
    }

    /// <summary>Moves an active contract to another room and updates its signed price to the new room's rate.</summary>
    public void TransferRoom(Guid newRoomId, decimal newMonthlyPrice)
    {
        if (Status != ContractStatus.Active)
            throw new BusinessRuleException("Only an active contract can be transferred to another room.");
        if (newRoomId == RoomId)
            throw new BusinessRuleException("Student is already assigned to this room.");
        if (newMonthlyPrice < 0)
            throw new BusinessRuleException("Contract price cannot be negative.");
        RoomId = newRoomId;
        MonthlyPrice = newMonthlyPrice;
    }

    /// <summary>The gate QR code of this contract stops working at the end of the last contract day (Vietnam time).</summary>
    public DateTime QrExpiresAtUtc() =>
        DateTime.SpecifyKind(EndDate.ToDateTime(TimeOnly.MaxValue).AddHours(-VietnamUtcOffsetHours), DateTimeKind.Utc);
}
