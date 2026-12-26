using DormHub.Domain.Common;

namespace DormHub.Domain.Entities;

public class Room
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BuildingId { get; private set; }
    public Building? Building { get; private set; }
    public string Number { get; private set; } = string.Empty;
    public int Capacity { get; private set; }

    /// <summary>Monthly room fee per resident (VND).</summary>
    public decimal MonthlyPrice { get; private set; }
    public RoomStatus Status { get; private set; } = RoomStatus.Available;

    public decimal LastElectricReading { get; private set; }
    public decimal LastWaterReading { get; private set; }

    private Room() { }

    public Room(Guid buildingId, string number, int capacity, decimal monthlyPrice)
    {
        if (string.IsNullOrWhiteSpace(number))
            throw new BusinessRuleException("Số phòng là bắt buộc.");
        if (capacity <= 0)
            throw new BusinessRuleException("Sức chứa phòng phải lớn hơn 0.");
        if (monthlyPrice < 0)
            throw new BusinessRuleException("Giá phòng không được âm.");

        BuildingId = buildingId;
        Number = number.Trim();
        Capacity = capacity;
        MonthlyPrice = monthlyPrice;
    }

    /// <summary>Returns true when the room is available and still has at least one free bed.</summary>
    public bool CanAccept(int currentOccupants) =>
        Status == RoomStatus.Available && currentOccupants < Capacity;

    /// <summary>Business rule: a room never exceeds its capacity.</summary>
    public void EnsureCanAccommodate(int currentOccupants)
    {
        if (Status == RoomStatus.Maintenance)
            throw new BusinessRuleException($"Phòng {Number} đang bảo trì.");
        if (!CanAccept(currentOccupants))
            throw new BusinessRuleException($"Phòng {Number} đã đầy ({currentOccupants}/{Capacity}).");
    }

    public void SetStatus(RoomStatus status) => Status = status;

    public void ChangeMonthlyPrice(decimal newMonthlyPrice)
    {
        if (newMonthlyPrice < 0)
            throw new BusinessRuleException("Giá phòng không được âm.");
        MonthlyPrice = newMonthlyPrice;
    }

    public void ChangeCapacity(int newCapacity, int currentOccupants)
    {
        if (newCapacity <= 0)
            throw new BusinessRuleException("Sức chứa phòng phải lớn hơn 0.");
        if (newCapacity < currentOccupants)
            throw new BusinessRuleException("Sức chứa mới thấp hơn số người đang ở.");
        Capacity = newCapacity;
    }

    public void RecordReadings(decimal electric, decimal water)
    {
        if (electric < LastElectricReading)
            throw new BusinessRuleException("Chỉ số điện không được thấp hơn lần trước.");
        if (water < LastWaterReading)
            throw new BusinessRuleException("Chỉ số nước không được thấp hơn lần trước.");
        LastElectricReading = electric;
        LastWaterReading = water;
    }

    /// <summary>Reverts the room's last meter readings when deleting the latest un-invoiced reading.</summary>
    public void RevertReadings(decimal previousElectric, decimal previousWater)
    {
        if (previousElectric < 0 || previousWater < 0)
            throw new BusinessRuleException("Chỉ số công tơ không được âm.");
        LastElectricReading = previousElectric;
        LastWaterReading = previousWater;
    }
}
