SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.RateLimitRejectionQueue', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.RateLimitRejectionQueue (
        DecisionEventId uniqueidentifier NOT NULL PRIMARY KEY,
        OutcomeEventId uniqueidentifier NOT NULL UNIQUE,
        RequestId uniqueidentifier NOT NULL,
        RecordedAtUtc datetimeoffset(7) NOT NULL,
        DecisionJson nvarchar(max) NOT NULL CHECK (ISJSON(DecisionJson) = 1),
        DecisionProof varbinary(1024) NOT NULL,
        OutcomeJson nvarchar(max) NOT NULL CHECK (ISJSON(OutcomeJson) = 1),
        OutcomeProof varbinary(1024) NOT NULL,
        DecisionJournaled bit NOT NULL DEFAULT 0,
        DecisionAcknowledged bit NOT NULL DEFAULT 0,
        OutcomeJournaled bit NOT NULL DEFAULT 0,
        OutcomeAcknowledged bit NOT NULL DEFAULT 0
    );
END;
IF OBJECT_ID('dbo.RateLimitOverflowSummaries', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.RateLimitOverflowSummaries (
        EventId uniqueidentifier NOT NULL PRIMARY KEY,
        IntervalStartUtc datetimeoffset(7) NOT NULL,
        IntervalEndUtc datetimeoffset(7) NOT NULL,
        RejectedCount bigint NOT NULL CHECK (RejectedCount >= 1),
        Status varchar(16) NOT NULL CHECK (Status IN ('open', 'closed')),
        RecordedAtUtc datetimeoffset(7) NULL,
        EventJson nvarchar(max) NULL CHECK (EventJson IS NULL OR ISJSON(EventJson) = 1),
        ReplayProof varbinary(1024) NULL,
        Journaled bit NOT NULL DEFAULT 0,
        EvidenceAcknowledged bit NOT NULL DEFAULT 0,
        CHECK (IntervalEndUtc > IntervalStartUtc),
        CHECK ((Status='open' AND RecordedAtUtc IS NULL AND EventJson IS NULL AND ReplayProof IS NULL)
            OR (Status='closed' AND RecordedAtUtc IS NOT NULL AND EventJson IS NOT NULL AND ReplayProof IS NOT NULL))
    );
    CREATE UNIQUE INDEX IX_RateLimitOverflowSummaries_Open
        ON dbo.RateLimitOverflowSummaries(IntervalStartUtc, IntervalEndUtc) WHERE Status = 'open';
END;
IF DATABASE_PRINCIPAL_ID('hospital_app') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.RateLimitRejectionQueue TO hospital_app;
    GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.RateLimitOverflowSummaries TO hospital_app;
END;
COMMIT;
