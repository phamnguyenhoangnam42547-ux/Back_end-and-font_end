# Sơ đồ lớp tầng Domain

```mermaid
classDiagram
    class Building {
        +Guid Id
        +string Name
        +string? Address
    }
    class Room {
        +Guid Id
        +string Number
        +int Capacity
        +decimal MonthlyPrice
        +RoomStatus Status
        +decimal LastElectricReading
        +decimal LastWaterReading
        +EnsureCanAccommodate(int occupants)
        +SetStatus(RoomStatus)
        +ChangeCapacity(int, int)
        +RecordReadings(decimal, decimal)
    }
    class Student {
        +Guid Id
        +string StudentCode
        +string FullName
        +string? Email
        +string? Phone
    }
    class DormApplication {
        +Guid Id
        +DateOnly StartDate
        +DateOnly EndDate
        +string? PreferredRoomType
        +string? Note
        +ApplicationStatus Status
        +string? RejectReason
        +Submit(...)$ DormApplication
        +Approve(Guid, DateTime)
        +Reject(Guid, string, DateTime)
        +Cancel()
    }
    class Contract {
        +Guid Id
        +string ContractNumber
        +DateOnly SignedOn
        +decimal MonthlyPrice
        +DateOnly StartDate
        +DateOnly EndDate
        +ContractStatus Status
        +string? TerminationReason
        +Create(...)$ Contract
        +FormatNumber(int, int)$ string
        +WholeMonths(DateOnly, DateOnly)$ int?
        +IsInEffectOn(DateOnly) bool
        +Terminate(DateOnly, string?)
        +Renew(DateOnly, DateOnly)
        +MarkExpired()
        +QrExpiresAtUtc() DateTime
    }
    class ContractHistory {
        +ContractAction Action
        +DateOnly? OldEndDate
        +DateOnly EndDate
        +string? Note
        +Guid? PerformedBy
        +DateTime OccurredAtUtc
    }
    class Invoice {
        +int Month
        +int Year
        +decimal ElectricKwh
        +decimal WaterM3
        +decimal TotalAmount
        +InvoiceStatus Status
        +Create(...)$ Invoice
        +MarkPaid(DateTime)
    }
    class AppUser {
        +string Username
        +string PasswordHash
        +UserRole Role
        +Guid? StudentId
    }
    class GateAccessLog {
        +DateTime ScannedAtUtc
        +bool Granted
        +string Reason
    }
    class BillingCalculator {
        <<static>>
        +ElectricityAmount(decimal) decimal
        +WaterAmount(decimal) decimal
    }

    Building "1" --> "*" Room
    Student "1" --> "*" DormApplication
    Student "1" --> "*" Contract
    Room "1" --> "*" Contract
    Contract "1" --> "*" Invoice
    Contract "1" --> "*" ContractHistory
    Contract "0..1" <-- "*" GateAccessLog
    Student "0..1" <-- "1" AppUser
    Invoice ..> BillingCalculator : giá trị do service tính
```
