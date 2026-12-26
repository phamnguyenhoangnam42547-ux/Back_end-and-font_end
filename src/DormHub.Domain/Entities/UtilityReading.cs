using DormHub.Domain.Common;

namespace DormHub.Domain.Entities;

/// <summary>
/// Electricity and water meter reading of a room for one month.
/// Readings are cumulative meter values; the consumption of the month is the difference
/// with the previous reading of the same room.
/// </summary>
public class UtilityReading
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid RoomId { get; private set; }
    public Room? Room { get; private set; }
    public int Month { get; private set; }
    public int Year { get; private set; }
    public decimal PreviousElectric { get; private set; }
    public decimal PreviousWater { get; private set; }
    public decimal ElectricReading { get; private set; }
    public decimal WaterReading { get; private set; }
    public bool IsInvoiced { get; private set; }
    public DateTime RecordedAtUtc { get; private set; }

    /// <summary>kWh consumed by the whole room in the month.</summary>
    public decimal ElectricUsage => ElectricReading - PreviousElectric;

    /// <summary>m3 of water consumed by the whole room in the month.</summary>
    public decimal WaterUsage => WaterReading - PreviousWater;

    private UtilityReading() { }

    public static UtilityReading Create(Guid roomId, int month, int year,
        decimal previousElectric, decimal previousWater,
        decimal electricReading, decimal waterReading, DateTime recordedAtUtc)
    {
        if (month is < 1 or > 12)
            throw new BusinessRuleException("Tháng phải từ 1 đến 12.");
        if (electricReading < previousElectric)
            throw new BusinessRuleException("Chỉ số điện không được thấp hơn lần trước.");
        if (waterReading < previousWater)
            throw new BusinessRuleException("Chỉ số nước không được thấp hơn lần trước.");

        return new UtilityReading
        {
            RoomId = roomId,
            Month = month,
            Year = year,
            PreviousElectric = previousElectric,
            PreviousWater = previousWater,
            ElectricReading = electricReading,
            WaterReading = waterReading,
            RecordedAtUtc = recordedAtUtc
        };
    }

    public void MarkInvoiced() => IsInvoiced = true;
}
