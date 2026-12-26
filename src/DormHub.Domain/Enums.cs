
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
    Terminated = 3,
    PendingStaffConfirmation = 4,
    PendingStudentConfirmation = 5,
    Rejected = 6
}

public enum InvoiceStatus
{
    Unpaid = 1,
    Paid = 2
}

public enum ContractAction
{
    Created = 1,
    Renewed = 2,
    Terminated = 3,
    Expired = 4,
    StaffConfirmed = 5,
    StudentConfirmed = 6,
    StudentRejected = 7,
    Transferred = 8,
    FileUploaded = 9,
    FileDeleted = 10,
    StaffCancelled = 11
}

/// <summary>How long a student registers to stay. The value is the number of months.</summary>
public enum StayTerm
{
    OneYear = 12,
    TwoYears = 24
}

public enum ApplicationStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4
}
