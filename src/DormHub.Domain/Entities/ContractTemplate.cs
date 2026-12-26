using DormHub.Domain.Common;

namespace DormHub.Domain.Entities;

/// <summary>
/// Editable shared contract template. Every update appends a new version so
/// administrators can audit past changes without overwriting history.
/// </summary>
public class ContractTemplate
{
    public const int MaxTitleLength = 200;
    public const int MaxPartyNameLength = 200;
    public const int MaxClauseLength = 3000;

    public const string DefaultTitle = "HỢP ĐỒNG LƯU TRÚ KÝ TÚC XÁ";
    public const string DefaultPartyAName = "Ban quản lý ký túc xá DormHub";
    public const string DefaultPaymentTerms =
        "Bên B thanh toán tiền phòng, tiền điện và tiền nước hằng tháng theo hóa đơn của Bên A, trước hạn ghi trên hóa đơn. Tiền điện và tiền nước được chia đều cho những người đang ở trong phòng.";
    public const string DefaultRenewalTerms =
        "Bên B muốn ở tiếp phải gia hạn chậm nhất vào ngày kết thúc hợp đồng.\n" +
        "Hợp đồng đã hết hạn không được gia hạn; Bên B nộp đơn đăng ký mới.\n" +
        "Bên B phải trả hết các hóa đơn trước khi chấm dứt hợp đồng trước hạn.";
    public const string DefaultGateAccessTerms =
        "Bên B dùng mã QR cá nhân để ra vào cổng. Mã QR chỉ có hiệu lực trong thời hạn hợp đồng và không được cho người khác sử dụng.";

    public Guid Id { get; private set; } = Guid.NewGuid();
    public int Version { get; private set; }
    public string Title { get; private set; } = DefaultTitle;
    public string PartyAName { get; private set; } = DefaultPartyAName;
    public string PaymentTerms { get; private set; } = DefaultPaymentTerms;
    public string RenewalAndTerminationTerms { get; private set; } = DefaultRenewalTerms;
    public string GateAccessTerms { get; private set; } = DefaultGateAccessTerms;
    public string? AdditionalTerms { get; private set; }
    public Guid? UpdatedBy { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    private ContractTemplate() { }

    public static ContractTemplate Create(
        int version,
        string title,
        string partyAName,
        string paymentTerms,
        string renewalAndTerminationTerms,
        string gateAccessTerms,
        string? additionalTerms,
        Guid? updatedBy,
        DateTime updatedAtUtc)
    {
        if (version <= 0)
            throw new BusinessRuleException("Phiên bản mẫu hợp đồng phải lớn hơn 0.");

        return new ContractTemplate
        {
            Version = version,
            Title = CleanRequired(title, MaxTitleLength, "Tiêu đề hợp đồng"),
            PartyAName = CleanRequired(partyAName, MaxPartyNameLength, "Tên Bên A"),
            PaymentTerms = CleanRequired(paymentTerms, MaxClauseLength, "Điều khoản thanh toán"),
            RenewalAndTerminationTerms = CleanRequired(renewalAndTerminationTerms, MaxClauseLength, "Điều khoản gia hạn và chấm dứt"),
            GateAccessTerms = CleanRequired(gateAccessTerms, MaxClauseLength, "Điều khoản ra vào ký túc xá"),
            AdditionalTerms = CleanOptional(additionalTerms, MaxClauseLength, "Điều khoản bổ sung"),
            UpdatedBy = updatedBy,
            UpdatedAtUtc = updatedAtUtc
        };
    }

    private static string CleanRequired(string? value, int maxLength, string field)
    {
        var cleaned = value?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(cleaned))
            throw new BusinessRuleException($"{field} là bắt buộc.");
        if (cleaned.Length > maxLength)
            throw new BusinessRuleException($"{field} không được vượt quá {maxLength} ký tự.");
        return cleaned;
    }

    private static string? CleanOptional(string? value, int maxLength, string field)
    {
        var cleaned = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (cleaned?.Length > maxLength)
            throw new BusinessRuleException($"{field} không được vượt quá {maxLength} ký tự.");
        return cleaned;
    }
}
