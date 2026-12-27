using System.ComponentModel.DataAnnotations;
using DormHub.Domain;
using DormHub.Domain.Entities;

namespace DormHub.Application.Dtos;

// ---- Common ----
/// <summary>Standard paginated response returned by <c>/paged</c> list endpoints.</summary>
public record PagedResult<T>(
    List<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);

// ---- Auth ----
public record LoginRequest(string Username, string Password);
public record LoginResponse(string AccessToken, DateTime ExpiresAtUtc, string Role, Guid? StudentId);

// ---- Students ----
public record CreateStudentRequest(string StudentCode, string FullName, string? Email, string? Phone, string Password);
public record UpdateStudentRequest(string FullName, string? Email, string? Phone);
public record StudentDto(Guid Id, string StudentCode, string FullName, string? Email, string? Phone)
{
    public string? Building { get; init; }
    public string? RoomNumber { get; init; }
    public ContractStatus? ContractStatus { get; init; }
}

// ---- Buildings and rooms ----
public record CreateBuildingRequest(string Name, string? Address);
public record UpdateBuildingRequest(string Name, string? Address);
public record BuildingDto(Guid Id, string Name, string? Address);
public record CreateRoomRequest(Guid BuildingId, string Number, int Capacity, decimal MonthlyPrice);
public record UpdateRoomRequest(int? Capacity, RoomStatus? Status, decimal? MonthlyPrice = null);
public record RoomDto(Guid Id, string Building, string Number, int Capacity, int Occupied, decimal MonthlyPrice, RoomStatus Status);
public record TransferRoomRequest(Guid ContractId, Guid TargetRoomId);
public record RoomResidentDto(Guid ContractId, Guid StudentId, string StudentCode, string FullName, DateOnly StartDate, DateOnly EndDate);

// ---- Dormitory applications ----
public record SubmitApplicationRequest(DateOnly StartDate,
    [Required, EnumDataType(typeof(StayTerm))] StayTerm? Term,
    [StringLength(DormApplication.MaxRoomTypeLength)] string? PreferredRoomType,
    [StringLength(DormApplication.MaxNoteLength)] string? Note);
public record ApproveApplicationRequest([Required] Guid? RoomId);
public record RejectApplicationRequest(
    [Required, StringLength(DormApplication.MaxRejectReasonLength, MinimumLength = DormApplication.MinRejectReasonLength)]
    string Reason);
public record ApplicationDto(Guid Id, Guid StudentId, string StudentCode, string StudentName,
    DateOnly StartDate, DateOnly EndDate, string? PreferredRoomType, string? Note,
    ApplicationStatus Status, string? RejectReason, DateTime SubmittedAtUtc, DateTime? ReviewedAtUtc);

// ---- Contracts ----
public record CreateContractRequest(Guid StudentId, Guid RoomId, DateOnly StartDate, DateOnly EndDate);
/// <param name="PerformedBy">Username of the account, or null when the system did it.</param>
public record ContractHistoryDto(ContractAction Action, DateOnly? OldEndDate, DateOnly EndDate, string? Note,
    string? PerformedBy, DateTime OccurredAtUtc);

public record RenewContractRequest(DateOnly NewEndDate);

public record ConfirmContractRequest;

public record RejectContractRequest(
    [StringLength(Contract.MaxTerminationReasonLength)]
    string? Reason);

public record TerminateContractRequest(
    [StringLength(Contract.MaxTerminationReasonLength, MinimumLength = Contract.MinTerminationReasonLength)]
    string? Reason);
public record ContractDto(Guid Id, Guid StudentId, string StudentCode, string StudentName,
    Guid RoomId, string Building, string RoomNumber, DateOnly StartDate, DateOnly EndDate,
    ContractStatus Status, DateOnly? TerminatedOn)
{
    public string? TerminationReason { get; init; }
    public string? ContractNumber { get; init; }
}

/// <summary>Editable shared contract template (versioned).</summary>
public record ContractTemplateDto(
    Guid Id,
    int Version,
    string Title,
    string PartyAName,
    string PaymentTerms,
    string RenewalAndTerminationTerms,
    string GateAccessTerms,
    string? AdditionalTerms,
    string? UpdatedBy,
    DateTime UpdatedAtUtc);

public record UpdateContractTemplateRequest(
    [Required, StringLength(ContractTemplate.MaxTitleLength)] string Title,
    [Required, StringLength(ContractTemplate.MaxPartyNameLength)] string PartyAName,
    [Required, StringLength(ContractTemplate.MaxClauseLength)] string PaymentTerms,
    [Required, StringLength(ContractTemplate.MaxClauseLength)] string RenewalAndTerminationTerms,
    [Required, StringLength(ContractTemplate.MaxClauseLength)] string GateAccessTerms,
    [StringLength(ContractTemplate.MaxClauseLength)] string? AdditionalTerms);

/// <summary>Metadata of the signed PDF/image file attached to a contract.</summary>
public record ContractFileDto(
    Guid Id,
    Guid ContractId,
    string FileName,
    string ContentType,
    long SizeBytes,
    int Version,
    string? UploadedBy,
    DateTime UploadedAtUtc);

/// <summary>Everything printed on the paper contract.</summary>
public record ContractDocumentDto(Guid Id, string ContractNumber, DateOnly SignedOn,
    string StudentCode, string StudentName, string? StudentEmail, string? StudentPhone,
    string Building, string? BuildingAddress, string RoomNumber, int RoomCapacity, decimal MonthlyPrice,
    DateOnly StartDate, DateOnly EndDate, int? DurationMonths, int DurationDays,
    ContractStatus Status, DateOnly? TerminatedOn, string? TerminationReason)
{
    public ContractTemplateDto? Template { get; init; }
    public ContractFileDto? UploadedFile { get; init; }
}
public record QrTokenDto(string Token, DateTime ExpiresAtUtc);

// ---- Utility readings ----
public record RecordReadingRequest(Guid RoomId, int Month, int Year, decimal ElectricReading, decimal WaterReading);
public record UtilityReadingDto(Guid Id, Guid RoomId, string Building, string RoomNumber, int Month, int Year,
    decimal PreviousElectric, decimal PreviousWater, decimal ElectricReading, decimal WaterReading,
    decimal ElectricUsage, decimal WaterUsage, DateTime RecordedAtUtc);

// ---- Invoices ----
/// <summary>
/// Readings may be omitted when the room's readings for the month were already recorded
/// through <c>POST /api/readings</c>; otherwise both are required.
/// </summary>
public record GenerateInvoicesRequest(Guid RoomId, int Month, int Year, decimal? ElectricReading, decimal? WaterReading);
public record BillShareDto(string StudentCode, string StudentName, decimal ElectricKwh, decimal WaterM3,
    decimal ElectricAmount, decimal WaterAmount, decimal RoomFee, decimal TotalAmount);
public record BillPreviewDto(Guid RoomId, string Building, string RoomNumber, int Month, int Year,
    decimal PreviousElectric, decimal PreviousWater, decimal ElectricReading, decimal WaterReading,
    decimal ElectricKwh, decimal WaterM3, decimal ElectricTotal, decimal WaterTotal,
    int ResidentCount, bool AlreadyInvoiced, List<BillShareDto> Shares);
public record InvoiceDto(Guid Id, Guid ContractId, string StudentCode, string StudentName, string Building,
    string RoomNumber, int Month, int Year, decimal ElectricKwh, decimal WaterM3,
    decimal ElectricAmount, decimal WaterAmount, decimal RoomFee, decimal TotalAmount,
    InvoiceStatus Status, DateOnly DueDate, DateTime? PaidAtUtc);

// ---- Gate ----
public record GateScanRequest(string Token);
public record GateScanResult(bool Granted, string Reason, string? StudentCode, string? StudentName, string? Room);
public record GateLogDto(Guid Id, Guid? ContractId, DateTime ScannedAtUtc, bool Granted, string Reason,
    string? StudentCode, string? StudentName, string? Room);
public record GateAccessCodeDto(Guid ContractId, string StudentCode, string StudentName, string Building,
    string RoomNumber, DateOnly StartDate, DateOnly EndDate, string Token, DateTime ExpiresAtUtc, bool IsRevoked);

// ---- Dashboard ----
public record MonthlyRevenueDto(int Month, decimal Billed, decimal Collected);
public record DashboardDto(int Year, int TotalRooms, int VacantRooms, int TotalBeds, int OccupiedBeds,
    int StudentCount, int ActiveContracts, decimal TotalRevenue, decimal YearRevenue,
    int UnpaidInvoices, decimal UnpaidAmount, int OverdueInvoices, List<MonthlyRevenueDto> Monthly);
