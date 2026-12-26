using DormHub.Domain.Common;

namespace DormHub.Domain.Entities;

public class Building
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Name { get; private set; } = string.Empty;
    public string? Address { get; private set; }
    public List<Room> Rooms { get; private set; } = new();

    private Building() { }

    public Building(string name, string? address)
    {
        Update(name, address);
    }

    public void Update(string name, string? address)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new BusinessRuleException("Tên tòa nhà là bắt buộc.");
        Name = name.Trim();
        Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
    }
}
