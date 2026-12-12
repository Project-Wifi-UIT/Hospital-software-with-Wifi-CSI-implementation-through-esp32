SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.ClinicalRecordAccessEvents', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ClinicalRecordAccessEvents (
        EventId uniqueidentifier NOT NULL PRIMARY KEY,
        RequestId uniqueidentifier NOT NULL,
        RecordedAtUtc datetimeoffset(7) NOT NULL,
        EventJson nvarchar(max) NOT NULL CHECK (ISJSON(EventJson) = 1),
        ReplayProof varbinary(1024) NULL,
        EvidenceAcknowledged bit NOT NULL DEFAULT 0
    );
    CREATE INDEX IX_ClinicalRecordAccessEvents_Request ON dbo.ClinicalRecordAccessEvents(RequestId, RecordedAtUtc);
    CREATE INDEX IX_ClinicalRecordAccessEvents_Pending ON dbo.ClinicalRecordAccessEvents(RecordedAtUtc)
        WHERE EvidenceAcknowledged = 0;
END;
IF COL_LENGTH('dbo.ClinicalRecordAccessEvents','ReplayProof') IS NULL
    ALTER TABLE dbo.ClinicalRecordAccessEvents ADD ReplayProof varbinary(1024) NULL;
IF DATABASE_PRINCIPAL_ID('hospital_app') IS NOT NULL
BEGIN
    GRANT SELECT, INSERT ON dbo.ClinicalRecordAccessEvents TO hospital_app;
    GRANT UPDATE ON dbo.ClinicalRecordAccessEvents(EvidenceAcknowledged) TO hospital_app;
END;
COMMIT;
