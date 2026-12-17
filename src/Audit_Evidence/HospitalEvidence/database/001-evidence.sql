-- Run against the independent evidence database as its administrator.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.EvidenceEvents', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EvidenceEvents (
        EventId uniqueidentifier NOT NULL PRIMARY KEY,
        RequestId uniqueidentifier NOT NULL,
        RecordedAtUtc datetimeoffset(7) NOT NULL,
        EventJson nvarchar(max) NOT NULL CHECK (ISJSON(EventJson) = 1),
        EventHash char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        AcknowledgedAtUtc datetimeoffset(7) NOT NULL,
        KeyId varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        Tag varchar(44) COLLATE Latin1_General_100_BIN2 NOT NULL
    );
    CREATE INDEX IX_EvidenceEvents_Recorded ON dbo.EvidenceEvents(RecordedAtUtc, EventId);
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.EvidenceEvents') AND name='IX_EvidenceEvents_Request')
    CREATE INDEX IX_EvidenceEvents_Request ON dbo.EvidenceEvents(RequestId);
IF DATABASE_PRINCIPAL_ID('evidence_writer') IS NULL CREATE ROLE evidence_writer;
GRANT SELECT, INSERT ON dbo.EvidenceEvents TO evidence_writer;
COMMIT;
