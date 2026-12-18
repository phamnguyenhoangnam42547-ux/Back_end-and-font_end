using Microsoft.EntityFrameworkCore;

namespace DormHub.Infrastructure.Persistence;

/// <summary>
/// The project creates its schema with <c>EnsureCreated</c>, which never adds tables to a database that
/// already exists. Tables introduced later are therefore created here with idempotent statements, so an
/// existing database (Docker volume, pgAdmin) keeps working without being dropped.
/// </summary>
public static class SchemaUpgrades
{
    private const string CreateUtilityReadings = """
        CREATE TABLE IF NOT EXISTS utility_readings (
            "Id" uuid NOT NULL,
            "RoomId" uuid NOT NULL,
            "Month" integer NOT NULL,
            "Year" integer NOT NULL,
            "PreviousElectric" numeric(18,2) NOT NULL,
            "PreviousWater" numeric(18,2) NOT NULL,
            "ElectricReading" numeric(18,2) NOT NULL,
            "WaterReading" numeric(18,2) NOT NULL,
            "RecordedAtUtc" timestamp with time zone NOT NULL,
            CONSTRAINT "PK_utility_readings" PRIMARY KEY ("Id"),
            CONSTRAINT "FK_utility_readings_rooms_RoomId" FOREIGN KEY ("RoomId") REFERENCES rooms ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_utility_readings_RoomId_Month_Year"
            ON utility_readings ("RoomId", "Month", "Year");
        """;

    private const string CreateGateAccessCodes = """
        CREATE TABLE IF NOT EXISTS gate_access_codes (
            "Id" uuid NOT NULL,
            "ContractId" uuid NOT NULL,
            "Token" character varying(500) NOT NULL,
            "ExpiresAtUtc" timestamp with time zone NOT NULL,
            "IsRevoked" boolean NOT NULL,
            "CreatedAtUtc" timestamp with time zone NOT NULL,
            "UpdatedAtUtc" timestamp with time zone NOT NULL,
            "RevokedAtUtc" timestamp with time zone NULL,
            CONSTRAINT "PK_gate_access_codes" PRIMARY KEY ("Id"),
            CONSTRAINT "FK_gate_access_codes_contracts_ContractId" FOREIGN KEY ("ContractId") REFERENCES contracts ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_gate_access_codes_ContractId"
            ON gate_access_codes ("ContractId");
        """;

    public static async Task ApplyAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsRelational()) return;
        await db.Database.ExecuteSqlRawAsync(CreateUtilityReadings, ct);
        await db.Database.ExecuteSqlRawAsync(CreateGateAccessCodes, ct);
    }
}
