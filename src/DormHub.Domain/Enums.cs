namespace DormHub.Domain;

public enum UserRole
{
    Admin = 1,
    Manager = 2,
    Student = 3
}

public enum RoomStatus
{
    Available = 1,
    Maintenance = 2
}

public enum ContractStatus
{
    Active = 1,
    Expired = 2,
    Terminated = 3
}

public enum InvoiceStatus
{
    Unpaid = 1,
    Paid = 2
}

/// <summary>How long a student registers to stay. The value is the number of months.</summary>
public enum StayTerm
{
    OneSemester = 5,
    SchoolYear = 10
}

public enum ApplicationStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4
}
