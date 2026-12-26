
using Microsoft.EntityFrameworkCore;

namespace DormHub.Infrastructure.Persistence;

/// <summary>
/// The project creates its schema with <c>EnsureCreated</c>, which never adds tables to a database that
/// already exists. Tables introduced later are therefore created here with idempotent statements, so an
/// existing database (Docker volume, pgAdmin) keeps working without being dropped.
/// </summary>
public static class SchemaUpgrades
{
    private const string AddContractTerminationReason = """
        ALTER TABLE contracts ADD COLUMN IF NOT EXISTS "TerminationReason" character varying(300);
        """;

    private const string AddContractConfirmationColumns = """
        ALTER TABLE contracts
            ADD COLUMN IF NOT EXISTS "StaffConfirmedAtUtc" timestamp with time zone;

        ALTER TABLE contracts
            ADD COLUMN IF NOT EXISTS "StudentConfirmedAtUtc" timestamp with time zone;

        ALTER TABLE contracts
            ADD COLUMN IF NOT EXISTS "RejectedAtUtc" timestamp with time zone;

        ALTER TABLE contracts
            ADD COLUMN IF NOT EXISTS "RejectionReason" character varying(300);

        ALTER TABLE contracts
            ALTER COLUMN "Status" TYPE character varying(40);
        """;

    private const string UpdateContractStudentUniqueIndex = """
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_contracts_StudentId_New"
            ON contracts ("StudentId")
            WHERE "Status" IN (
                'Active',
                'PendingStaffConfirmation',
                'PendingStudentConfirmation'
            );

        DROP INDEX IF EXISTS "IX_contracts_StudentId";

        ALTER INDEX "IX_contracts_StudentId_New"
            RENAME TO "IX_contracts_StudentId";
        """;

    /// <summary>
    /// Existing contracts get a number per start year and the current price of their room.
    /// </summary>
    private const string AddContractDocumentColumns = """
        ALTER TABLE contracts ADD COLUMN IF NOT EXISTS "ContractNumber" character varying(20);
        ALTER TABLE contracts ADD COLUMN IF NOT EXISTS "SignedOn" date;
        ALTER TABLE contracts ADD COLUMN IF NOT EXISTS "MonthlyPrice" numeric(18,0);
        UPDATE contracts c
        SET "ContractNumber" = n.number, "SignedOn" = c."StartDate", "MonthlyPrice" = n.price
        FROM (
            SELECT k."Id", r."MonthlyPrice" AS price,
                   'HD-' || to_char(k."StartDate", 'YYYY') || '-' || lpad((row_number() OVER (
                       PARTITION BY to_char(k."StartDate", 'YYYY') ORDER BY k."StartDate", k."Id"))::text, 4, '0') AS number
            FROM contracts k JOIN rooms r ON r."Id" = k."RoomId"
        ) n
        WHERE n."Id" = c."Id" AND c."ContractNumber" IS NULL;
        ALTER TABLE contracts ALTER COLUMN "ContractNumber" SET NOT NULL;
        ALTER TABLE contracts ALTER COLUMN "SignedOn" SET NOT NULL;
        ALTER TABLE contracts ALTER COLUMN "MonthlyPrice" SET NOT NULL;
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_contracts_ContractNumber" ON contracts ("ContractNumber");
        """;

    /// <summary>
    /// Contracts made before this table existed start with an empty history.
    /// </summary>
    private const string CreateContractHistories = """
        CREATE TABLE IF NOT EXISTS contract_histories (
            "Id" uuid NOT NULL,
            "ContractId" uuid NOT NULL,
            "Action" character varying(20) NOT NULL,
            "OldEndDate" date,
            "EndDate" date NOT NULL,
            "Note" character varying(300),
            "PerformedBy" uuid,
            "OccurredAtUtc" timestamp with time zone NOT NULL,
            CONSTRAINT "PK_contract_histories" PRIMARY KEY ("Id"),
            CONSTRAINT "FK_contract_histories_contracts_ContractId" FOREIGN KEY ("ContractId") REFERENCES contracts ("Id") ON DELETE RESTRICT
        );
        CREATE INDEX IF NOT EXISTS "IX_contract_histories_ContractId" ON contract_histories ("ContractId");
        """;

    private const string CreateDormApplications = """
        CREATE TABLE IF NOT EXISTS dorm_applications (
            "Id" uuid NOT NULL,
            "StudentId" uuid NOT NULL,
            "StartDate" date NOT NULL,
            "EndDate" date NOT NULL,
            "PreferredRoomType" character varying(50),
            "Note" character varying(500),
            "Status" character varying(20) NOT NULL,
            "RejectReason" character varying(300),
            "SubmittedAtUtc" timestamp with time zone NOT NULL,
            "ReviewedAtUtc" timestamp with time zone,
            "ReviewedBy" uuid,
            CONSTRAINT "PK_dorm_applications" PRIMARY KEY ("Id"),
            CONSTRAINT "FK_dorm_applications_students_StudentId" FOREIGN KEY ("StudentId") REFERENCES students ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_dorm_applications_StudentId"
            ON dorm_applications ("StudentId") WHERE "Status" = 'Pending';
        """;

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

    private const string AddUtilityReadingInvoicedFlag = """
        ALTER TABLE utility_readings
            ADD COLUMN IF NOT EXISTS "IsInvoiced" boolean NOT NULL DEFAULT false;

        UPDATE utility_readings u
        SET "IsInvoiced" = true
        WHERE u."IsInvoiced" = false
          AND EXISTS (
              SELECT 1 FROM invoices i
              JOIN contracts c ON c."Id" = i."ContractId"
              WHERE c."RoomId" = u."RoomId"
                AND i."Month" = u."Month"
                AND i."Year" = u."Year"
          );
        """;

    private const string AddContractTemplateVersion = """
        ALTER TABLE contracts
            ADD COLUMN IF NOT EXISTS "TemplateVersion" integer;
        """;

    private const string CreateContractTemplatesAndFiles = """
        CREATE TABLE IF NOT EXISTS contract_templates (
            "Id" uuid NOT NULL,
            "Version" integer NOT NULL,
            "Title" character varying(200) NOT NULL,
            "PartyAName" character varying(200) NOT NULL,
            "PaymentTerms" character varying(3000) NOT NULL,
            "RenewalAndTerminationTerms" character varying(3000) NOT NULL,
            "GateAccessTerms" character varying(3000) NOT NULL,
            "AdditionalTerms" character varying(3000),
            "UpdatedBy" uuid,
            "UpdatedAtUtc" timestamp with time zone NOT NULL,
            CONSTRAINT "PK_contract_templates" PRIMARY KEY ("Id")
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_contract_templates_Version"
            ON contract_templates ("Version");

        CREATE TABLE IF NOT EXISTS contract_files (
            "Id" uuid NOT NULL,
            "ContractId" uuid NOT NULL,
            "FileName" character varying(255) NOT NULL,
            "ContentType" character varying(100) NOT NULL,
            "SizeBytes" bigint NOT NULL,
            "Content" bytea NOT NULL,
            "Version" integer NOT NULL,
            "UploadedBy" uuid,
            "UploadedAtUtc" timestamp with time zone NOT NULL,
            CONSTRAINT "PK_contract_files" PRIMARY KEY ("Id"),
            CONSTRAINT "FK_contract_files_contracts_ContractId" FOREIGN KEY ("ContractId") REFERENCES contracts ("Id") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_contract_files_ContractId"
            ON contract_files ("ContractId");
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

    public static async Task ApplyAsync(
        AppDbContext db,
        CancellationToken ct = default)
    {
        if (!db.Database.IsRelational())
            return;

        await db.Database.ExecuteSqlRawAsync(
            AddContractTerminationReason, ct);

        await db.Database.ExecuteSqlRawAsync(
            AddContractDocumentColumns, ct);

        await db.Database.ExecuteSqlRawAsync(
            AddContractConfirmationColumns, ct);

        await db.Database.ExecuteSqlRawAsync(
            UpdateContractStudentUniqueIndex, ct);

        await db.Database.ExecuteSqlRawAsync(
            CreateContractHistories, ct);

        await db.Database.ExecuteSqlRawAsync(
            CreateDormApplications, ct);

        await db.Database.ExecuteSqlRawAsync(
            CreateUtilityReadings, ct);

        await db.Database.ExecuteSqlRawAsync(
            AddUtilityReadingInvoicedFlag, ct);

        await db.Database.ExecuteSqlRawAsync(
            AddContractTemplateVersion, ct);

        await db.Database.ExecuteSqlRawAsync(
            CreateContractTemplatesAndFiles, ct);

        await db.Database.ExecuteSqlRawAsync(
            CreateGateAccessCodes, ct);
    }
}
