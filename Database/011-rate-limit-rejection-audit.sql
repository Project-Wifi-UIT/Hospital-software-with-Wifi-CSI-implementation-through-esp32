SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF (OBJECT_ID('dbo.RateLimitRejectionQueue', 'U') IS NOT NULL AND COL_LENGTH('dbo.RateLimitRejectionQueue', 'ProcessInstanceId') IS NULL)
    OR (OBJECT_ID('dbo.RateLimitOverflowSummaries', 'U') IS NOT NULL AND COL_LENGTH('dbo.RateLimitOverflowSummaries', 'OpenProof') IS NULL)
    THROW 51001, 'Earlier migration 011 schema detected. Preserve and retire the staging tables before applying this version.', 1;

IF OBJECT_ID('dbo.RateLimitRejectionQueue', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.RateLimitRejectionQueue (
        DecisionEventId uniqueidentifier NOT NULL PRIMARY KEY,
        OutcomeEventId uniqueidentifier NULL,
        OutcomeRecordedAtUtc datetimeoffset(7) NULL,
        ProcessInstanceId uniqueidentifier NOT NULL,
        RequestId uniqueidentifier NOT NULL,
        RecordedAtUtc datetimeoffset(7) NOT NULL,
        DecisionJson nvarchar(max) NOT NULL CHECK (ISJSON(DecisionJson) = 1),
        DecisionProof varbinary(1024) NOT NULL,
        OutcomeJson nvarchar(max) NULL CHECK (ISJSON(OutcomeJson) = 1),
        OutcomeProof varbinary(1024) NULL,
        DecisionJournaled bit NOT NULL DEFAULT 0,
        DecisionJournaledProof varbinary(1024) NULL,
        DecisionAcknowledged bit NOT NULL DEFAULT 0,
        DecisionAcknowledgedProof varbinary(1024) NULL,
        OutcomeJournaled bit NOT NULL DEFAULT 0,
        OutcomeJournaledProof varbinary(1024) NULL,
        OutcomeAcknowledged bit NOT NULL DEFAULT 0,
        OutcomeAcknowledgedProof varbinary(1024) NULL,
        CHECK ((DecisionJournaled=0 AND DecisionJournaledProof IS NULL) OR (DecisionJournaled=1 AND DecisionJournaledProof IS NOT NULL)),
        CHECK ((DecisionAcknowledged=0 AND DecisionAcknowledgedProof IS NULL) OR (DecisionAcknowledged=1 AND DecisionAcknowledgedProof IS NOT NULL)),
        CHECK ((OutcomeJournaled=0 AND OutcomeJournaledProof IS NULL) OR (OutcomeJournaled=1 AND OutcomeJournaledProof IS NOT NULL)),
        CHECK ((OutcomeAcknowledged=0 AND OutcomeAcknowledgedProof IS NULL) OR (OutcomeAcknowledged=1 AND OutcomeAcknowledgedProof IS NOT NULL)),
        CHECK ((OutcomeEventId IS NULL AND OutcomeRecordedAtUtc IS NULL AND OutcomeJson IS NULL AND OutcomeProof IS NULL
                AND OutcomeJournaled=0 AND OutcomeAcknowledged=0)
            OR (OutcomeEventId IS NOT NULL AND OutcomeRecordedAtUtc IS NOT NULL AND OutcomeJson IS NOT NULL AND OutcomeProof IS NOT NULL))
    );
    CREATE UNIQUE INDEX IX_RateLimitRejectionQueue_OutcomeEventId
        ON dbo.RateLimitRejectionQueue(OutcomeEventId) WHERE OutcomeEventId IS NOT NULL;
END;
IF OBJECT_ID('dbo.RateLimitOverflowSummaries', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.RateLimitOverflowSummaries (
        EventId uniqueidentifier NOT NULL PRIMARY KEY,
        IntervalStartUtc datetimeoffset(7) NOT NULL,
        IntervalEndUtc datetimeoffset(7) NOT NULL,
        RejectedCount bigint NOT NULL CHECK (RejectedCount >= 1),
        OpenProof varbinary(1024) NULL,
        Status varchar(16) NOT NULL CHECK (Status IN ('open', 'closed', 'tampered')),
        RecordedAtUtc datetimeoffset(7) NULL,
        EventJson nvarchar(max) NULL CHECK (EventJson IS NULL OR ISJSON(EventJson) = 1),
        ReplayProof varbinary(1024) NULL,
        Journaled bit NOT NULL DEFAULT 0,
        JournaledProof varbinary(1024) NULL,
        EvidenceAcknowledged bit NOT NULL DEFAULT 0,
        AcknowledgedProof varbinary(1024) NULL,
        CHECK ((Journaled=0 AND JournaledProof IS NULL) OR (Journaled=1 AND JournaledProof IS NOT NULL)),
        CHECK ((EvidenceAcknowledged=0 AND AcknowledgedProof IS NULL) OR (EvidenceAcknowledged=1 AND AcknowledgedProof IS NOT NULL)),
        CHECK (IntervalEndUtc > IntervalStartUtc),
        CHECK (Status='tampered' OR (Status='open' AND OpenProof IS NOT NULL AND RecordedAtUtc IS NULL AND EventJson IS NULL AND ReplayProof IS NULL)
            OR (Status='closed' AND RecordedAtUtc IS NOT NULL AND EventJson IS NOT NULL AND ReplayProof IS NOT NULL))
    );
    CREATE UNIQUE INDEX IX_RateLimitOverflowSummaries_Open
        ON dbo.RateLimitOverflowSummaries(IntervalStartUtc, IntervalEndUtc) WHERE Status = 'open';
END;
IF OBJECT_ID('dbo.RateLimitAuditOwners', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.RateLimitAuditOwners (
        ProcessInstanceId uniqueidentifier NOT NULL PRIMARY KEY,
        LeaseExpiresUtc datetimeoffset(7) NOT NULL
    );
END;
IF OBJECT_ID('dbo.RateLimitCommitSlots', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.RateLimitCommitSlots (
        Slot smallint NOT NULL PRIMARY KEY CHECK (Slot >= 0 AND Slot < 1024),
        Sequence bigint NOT NULL UNIQUE,
        CommitToken uniqueidentifier NOT NULL,
        RecordedAtUtc datetimeoffset(7) NOT NULL
    );
    CREATE INDEX IX_RateLimitCommitSlots_Token ON dbo.RateLimitCommitSlots(CommitToken);
END;
IF DATABASE_PRINCIPAL_ID('hospital_app') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.RateLimitAuditOwners TO hospital_app;
    GRANT SELECT, INSERT, UPDATE ON dbo.RateLimitCommitSlots TO hospital_app;
    GRANT SELECT, INSERT, DELETE ON dbo.RateLimitRejectionQueue TO hospital_app;
    GRANT SELECT, INSERT, DELETE ON dbo.RateLimitOverflowSummaries TO hospital_app;
    REVOKE UPDATE ON dbo.RateLimitRejectionQueue FROM hospital_app;
    REVOKE UPDATE ON dbo.RateLimitOverflowSummaries FROM hospital_app;
    GRANT UPDATE ON dbo.RateLimitRejectionQueue
        (OutcomeEventId, OutcomeRecordedAtUtc, OutcomeJson, OutcomeProof,
         DecisionJournaled, DecisionJournaledProof, DecisionAcknowledged, DecisionAcknowledgedProof,
         OutcomeJournaled, OutcomeJournaledProof, OutcomeAcknowledged, OutcomeAcknowledgedProof) TO hospital_app;
    GRANT UPDATE ON dbo.RateLimitOverflowSummaries
        (RejectedCount, OpenProof, Status, RecordedAtUtc, EventJson, ReplayProof,
         Journaled, JournaledProof, EvidenceAcknowledged, AcknowledgedProof) TO hospital_app;
END;
COMMIT;
