
using DormHub.Domain.Common;

namespace DormHub.Domain.Entities;

public class Contract
{
    public const int MinimumDurationDays = 30;
    public const int MinTerminationReasonLength = 5;
    public const int MaxTerminationReasonLength = 300;

    private const int VietnamUtcOffsetHours = 7;

    public Guid Id { get; private set; } = Guid.NewGuid();

    public string ContractNumber { get; private set; } = string.Empty;
    public DateOnly SignedOn { get; private set; }

    public decimal MonthlyPrice { get; private set; }

    public Guid StudentId { get; private set; }
    public Student? Student { get; private set; }

    public Guid RoomId { get; private set; }
    public Room? Room { get; private set; }

    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }

    public ContractStatus Status { get; private set; }
        = ContractStatus.PendingStaffConfirmation;

    public DateOnly? TerminatedOn { get; private set; }
    public string? TerminationReason { get; private set; }

    // Thời điểm nhân viên xác nhận hợp đồng.
    public DateTime? StaffConfirmedAtUtc { get; private set; }

    // Thời điểm sinh viên đồng ý hợp đồng.
    public DateTime? StudentConfirmedAtUtc { get; private set; }

    // Thời điểm sinh viên từ chối hợp đồng.
    public DateTime? RejectedAtUtc { get; private set; }

    // Lý do sinh viên từ chối hoặc nhân viên hủy.
    public string? RejectionReason { get; private set; }

    // Phiên bản mẫu hợp đồng tại thời điểm tạo (0 = mẫu mặc định, null = hợp đồng cũ trước nâng cấp).
    public int? TemplateVersion { get; private set; }

    private Contract() { }

    public static Contract Create(
        Guid studentId,
        Guid roomId,
        DateOnly start,
        DateOnly end,
        DateOnly today,
        string contractNumber,
        decimal monthlyPrice)
    {
        if (end <= start)
            throw new BusinessRuleException(
                "Ngày kết thúc hợp đồng phải sau ngày bắt đầu.");

        if (end.DayNumber - start.DayNumber < MinimumDurationDays)
            throw new BusinessRuleException(
                $"Hợp đồng phải kéo dài ít nhất {MinimumDurationDays} ngày.");

        if (end < today)
            throw new BusinessRuleException(
                "Ngày kết thúc hợp đồng đã ở quá khứ.");

        if (string.IsNullOrWhiteSpace(contractNumber))
            throw new BusinessRuleException(
                "Số hợp đồng là bắt buộc.");

        if (monthlyPrice < 0)
            throw new BusinessRuleException(
                "Giá hợp đồng không được âm.");

        return new Contract
        {
            ContractNumber = contractNumber,
            SignedOn = today,
            MonthlyPrice = monthlyPrice,
            StudentId = studentId,
            RoomId = roomId,
            StartDate = start,
            EndDate = end,
            Status = ContractStatus.PendingStaffConfirmation
        };
    }

    public static string NumberPrefix(int year) =>
        $"HD-{year}-";

    public static string FormatNumber(int year, int sequence) =>
        $"{NumberPrefix(year)}{sequence:0000}";

    public static int? WholeMonths(DateOnly start, DateOnly end)
    {
        var months =
            (end.Year - start.Year) * 12 + end.Month - start.Month;

        return months > 0 && start.AddMonths(months) == end
            ? months
            : null;
    }

    /// <summary>
    /// Kiểm tra hợp đồng có đang giữ chỗ trong phòng hay không.
    /// Bao gồm hợp đồng đang chờ xác nhận, kể cả khi chưa đến ngày bắt đầu.
    /// </summary>
    public bool HoldsRoomCapacityOn(DateOnly date) =>
        (Status is ContractStatus.Active
            or ContractStatus.PendingStaffConfirmation
            or ContractStatus.PendingStudentConfirmation)
        && EndDate >= date;

    /// <summary>
    /// Hợp đồng có hiệu lực thực tế.
    /// Chỉ hợp đồng Active mới được xem là có hiệu lực.
    /// </summary>
    public bool IsInEffectOn(DateOnly date) =>
        Status == ContractStatus.Active &&
        date >= StartDate &&
        date <= EndDate;

    /// <summary>
    /// Nhân viên xác nhận hợp đồng.
    /// Chỉ được xác nhận khi hợp đồng đang chờ nhân viên.
    /// </summary>
    public void ConfirmByStaff(DateTime utcNow)
    {
        if (Status != ContractStatus.PendingStaffConfirmation)
            throw new BusinessRuleException(
                "Chỉ hợp đồng chờ nhân viên xác nhận mới được nhân viên xác nhận.");

        var today = DateOnly.FromDateTime(utcNow.AddHours(VietnamUtcOffsetHours));
        if (EndDate < today)
            throw new BusinessRuleException(
                "Hợp đồng đã quá ngày kết thúc; không thể xác nhận.");

        StaffConfirmedAtUtc = utcNow;
        Status = ContractStatus.PendingStudentConfirmation;
    }

    /// <summary>
    /// Sinh viên đồng ý hợp đồng.
    /// Hợp đồng chỉ có hiệu lực sau bước này.
    /// </summary>
    public void ConfirmByStudent(DateTime utcNow)
    {
        if (Status != ContractStatus.PendingStudentConfirmation)
            throw new BusinessRuleException(
                "Chỉ hợp đồng chờ sinh viên xác nhận mới được sinh viên đồng ý.");

        var today = DateOnly.FromDateTime(utcNow.AddHours(VietnamUtcOffsetHours));
        if (EndDate < today)
            throw new BusinessRuleException(
                "Hợp đồng đã quá ngày kết thúc; không thể xác nhận.");

        StudentConfirmedAtUtc = utcNow;
        Status = ContractStatus.Active;
    }

    public void AssignTemplateVersion(int version) => TemplateVersion = version;

    public void UpdateMonthlyPrice(decimal newMonthlyPrice)
    {
        if (newMonthlyPrice < 0)
            throw new BusinessRuleException("Giá hợp đồng không được âm.");
        MonthlyPrice = newMonthlyPrice;
    }

    /// <summary>
    /// Nhân viên hủy hợp đồng tạo nhầm khi vẫn đang chờ nhân viên xác nhận.
    /// Giải phóng chỗ ở trong phòng ngay lập tức.
    /// </summary>
    public void CancelByStaff(DateTime utcNow, string? reason = null)
    {
        if (Status != ContractStatus.PendingStaffConfirmation)
            throw new BusinessRuleException(
                "Chỉ hợp đồng đang chờ nhân viên xác nhận mới được nhân viên hủy.");

        var cleaned = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (cleaned?.Length > MaxTerminationReasonLength)
            throw new BusinessRuleException(
                $"Lý do hủy không được vượt quá {MaxTerminationReasonLength} ký tự.");

        RejectionReason = cleaned;
        RejectedAtUtc = utcNow;
        Status = ContractStatus.Rejected;
    }

    /// <summary>
    /// Sinh viên từ chối hợp đồng.
    /// </summary>
    public void RejectByStudent(
        DateTime utcNow,
        string? reason = null)
    {
        if (Status != ContractStatus.PendingStudentConfirmation)
            throw new BusinessRuleException(
                "Chỉ hợp đồng chờ sinh viên xác nhận mới được từ chối.");

        var cleaned = string.IsNullOrWhiteSpace(reason)
            ? null
            : reason.Trim();

        if (cleaned?.Length > MaxTerminationReasonLength)
            throw new BusinessRuleException(
                $"Lý do từ chối không được vượt quá {MaxTerminationReasonLength} ký tự.");

        RejectionReason = cleaned;
        RejectedAtUtc = utcNow;
        Status = ContractStatus.Rejected;
    }

    public void Terminate(DateOnly today, string? reason = null)
    {
        if (Status != ContractStatus.Active)
            throw new BusinessRuleException(
                "Chỉ hợp đồng đang hiệu lực mới được chấm dứt.");

        string? cleaned = null;
        if (reason is not null)
        {
            cleaned = reason.Trim();
            if (cleaned.Length is < MinTerminationReasonLength
                or > MaxTerminationReasonLength)
            {
                throw new BusinessRuleException(
                    $"Lý do chấm dứt phải từ {MinTerminationReasonLength} đến {MaxTerminationReasonLength} ký tự.");
            }
        }

        Status = ContractStatus.Terminated;
        TerminatedOn = today;
        TerminationReason = cleaned;
    }

    public void Renew(DateOnly newEndDate, DateOnly today)
    {
        if (Status != ContractStatus.Active)
            throw new BusinessRuleException(
                "Chỉ hợp đồng đang hiệu lực mới được gia hạn.");

        if (EndDate < today)
            throw new BusinessRuleException(
                "Hợp đồng này đã kết thúc; sinh viên phải nộp đơn đăng ký mới.");

        if (newEndDate <= EndDate)
            throw new BusinessRuleException(
                "Ngày kết thúc mới phải sau ngày kết thúc hiện tại.");

        EndDate = newEndDate;
    }

    public void MarkExpired()
    {
        if (Status is ContractStatus.Active
            or ContractStatus.PendingStaffConfirmation
            or ContractStatus.PendingStudentConfirmation)
        {
            Status = ContractStatus.Expired;
        }
    }

    /// <summary>
    /// QR code expires at the end of the last contract day (Vietnam time).
    /// </summary>
    public DateTime QrExpiresAtUtc() =>
        DateTime.SpecifyKind(
            EndDate.ToDateTime(TimeOnly.MaxValue)
                .AddHours(-VietnamUtcOffsetHours),
            DateTimeKind.Utc);
}
