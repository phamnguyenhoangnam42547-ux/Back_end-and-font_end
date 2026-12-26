using DormHub.Domain.Common;

namespace DormHub.Domain.Entities;

/// <summary>
/// Signed contract document file (PDF or image) attached to a specific contract.
/// Stored in PostgreSQL so deployments remain self-contained across container restarts.
/// </summary>
public class ContractFile
{
    public const int MaxSizeBytes = 10 * 1024 * 1024; // 10 MB
    public const int MaxFileNameLength = 255;

    private static readonly Dictionary<string, string[]> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["application/pdf"] = new[] { ".pdf" },
        ["image/png"] = new[] { ".png" },
        ["image/jpeg"] = new[] { ".jpg", ".jpeg" },
        ["image/webp"] = new[] { ".webp" }
    };

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ContractId { get; private set; }
    public Contract? Contract { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public byte[] Content { get; private set; } = Array.Empty<byte>();
    public int Version { get; private set; } = 1;
    public Guid? UploadedBy { get; private set; }
    public DateTime UploadedAtUtc { get; private set; }

    private ContractFile() { }

    public ContractFile(
        Guid contractId,
        string fileName,
        string contentType,
        byte[] content,
        Guid? uploadedBy,
        DateTime uploadedAtUtc)
    {
        ContractId = contractId;
        Replace(fileName, contentType, content, uploadedBy, uploadedAtUtc, isInitial: true);
    }

    public void Replace(
        string fileName,
        string contentType,
        byte[] content,
        Guid? uploadedBy,
        DateTime uploadedAtUtc) =>
        Replace(fileName, contentType, content, uploadedBy, uploadedAtUtc, isInitial: false);

    private void Replace(
        string fileName,
        string contentType,
        byte[] content,
        Guid? uploadedBy,
        DateTime uploadedAtUtc,
        bool isInitial)
    {
        if (content is null || content.Length == 0)
            throw new BusinessRuleException("Tệp hợp đồng trống.");
        if (content.Length > MaxSizeBytes)
            throw new BusinessRuleException($"Kích thước tệp hợp đồng không được vượt quá {MaxSizeBytes / (1024 * 1024)} MB.");

        var safeName = Path.GetFileName((fileName ?? string.Empty).Trim().Replace('\\', '/'));
        var normalizedType = contentType?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalizedType == "image/jpg")
            normalizedType = "image/jpeg";
        if (string.IsNullOrEmpty(normalizedType) || normalizedType == "application/octet-stream")
        {
            normalizedType = Path.GetExtension(safeName).ToLowerInvariant() switch
            {
                ".pdf" => "application/pdf",
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".webp" => "image/webp",
                _ => normalizedType
            };
        }

        if (!AllowedContentTypes.TryGetValue(normalizedType, out var allowedExtensions))
            throw new BusinessRuleException("Chỉ hỗ trợ tệp PDF, PNG, JPG hoặc WEBP.");

        if (!MatchesMagicBytes(normalizedType, content))
            throw new BusinessRuleException("Nội dung tệp không khớp với định dạng đã khai báo.");

        if (string.IsNullOrWhiteSpace(safeName))
            safeName = $"contract{allowedExtensions[0]}";
        if (safeName.Length > MaxFileNameLength)
            safeName = safeName[..MaxFileNameLength];

        var ext = Path.GetExtension(safeName);
        if (!allowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            safeName = $"{Path.GetFileNameWithoutExtension(safeName)}{allowedExtensions[0]}";

        FileName = safeName;
        ContentType = normalizedType;
        SizeBytes = content.Length;
        Content = content;
        Version = isInitial ? 1 : Version + 1;
        UploadedBy = uploadedBy;
        UploadedAtUtc = uploadedAtUtc;
    }

    private static bool MatchesMagicBytes(string contentType, byte[] data) => contentType switch
    {
        "application/pdf" => data.Length >= 4
            && data[0] == 0x25 && data[1] == 0x50 && data[2] == 0x44 && data[3] == 0x46, // %PDF
        "image/png" => data.Length >= 8
            && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47
            && data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A,
        "image/jpeg" => data.Length >= 3
            && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF,
        "image/webp" => data.Length >= 12
            && data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F'
            && data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P',
        _ => false
    };
}
