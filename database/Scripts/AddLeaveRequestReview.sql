-- Xác minh đích và backup theo database/updateSQL.txt trước khi chạy toàn bộ file.
-- Hỗ trợ baseline #7 và chạy lại ở đúng #8. Metadata lệch phải được đối chiếu riêng.
DECLARE @ExpectedInstance sysname = NULL;
DECLARE @ExpectedDatabase sysname = NULL;

SET NOCOUNT ON;

IF @@TRANCOUNT <> 0
BEGIN
    RAISERROR(N'Hãy mở cửa sổ query mới không có transaction đang chạy.', 16, 1);
    RETURN;
END;

DECLARE @ActualInstance sysname = CONVERT(sysname, SERVERPROPERTY(N'ServerName'));
DECLARE @Message nvarchar(2048);

IF NULLIF(TRIM(@ExpectedInstance), N'') IS NULL OR NULLIF(TRIM(@ExpectedDatabase), N'') IS NULL
    THROW 51480, N'Hãy điền @ExpectedInstance và @ExpectedDatabase đã xác minh trước khi chạy AddLeaveRequestReview.', 1;

IF @ActualInstance IS NULL OR DB_ID() <= 4
    OR @ActualInstance COLLATE Latin1_General_100_CI_AS <> @ExpectedInstance COLLATE Latin1_General_100_CI_AS
    OR DATALENGTH(@ActualInstance) <> DATALENGTH(@ExpectedInstance)
    OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
    OR DATALENGTH(DB_NAME()) <> DATALENGTH(@ExpectedDatabase)
BEGIN
    SET @Message = CONCAT(N'Đích không khớp. Kết nối hiện tại: ', @ActualInstance, N' / ', DB_NAME(), N'.');
    THROW 51481, @Message, 1;
END;

IF COALESCE(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'), 0) <> 1
    THROW 51482, N'Cần quyền VIEW DEFINITION trên database đích để đối chiếu đầy đủ metadata.', 1;

SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET IMPLICIT_TRANSACTIONS OFF;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRShiftManagement:AddNotifications', @LockMode = N'Exclusive',
        @LockOwner = N'Transaction', @LockTimeout = 10000;
    IF COALESCE(@LockResult, -999) NOT IN (0, 1)
        THROW 51483, N'Không lấy được khóa triển khai database.', 1;

    DECLARE @LeaveObjectId int = OBJECT_ID(N'dbo.LeaveRequests', N'U');
    IF @LeaveObjectId IS NULL OR OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
        THROW 51484, N'Thiếu dbo.LeaveRequests hoặc migration history.', 1;

    DECLARE @MigrationId nvarchar(150) = N'20261206032034_AddLeaveRequestReview';
    DECLARE @RequiredHistory TABLE (Id nvarchar(150) PRIMARY KEY);
    INSERT INTO @RequiredHistory VALUES
        (N'20261102064120_InitialAuthentication'),
        (N'20261107083846_AddShiftManagement'),
        (N'20261117041914_AddEmployeeProfiles'),
        (N'20261201064335_AddNotifications'),
        (N'20261201133748_AddAttendance'),
        (N'20261202021603_AddLeaveRequests'),
        (N'20261202090215_AddShiftChangeRequests');

    IF EXISTS (
        SELECT Id FROM @RequiredHistory
        EXCEPT SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE ProductVersion = N'9.0.2'
    ) OR EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory h
        WHERE h.ProductVersion <> N'9.0.2'
           OR (h.MigrationId <> @MigrationId AND NOT EXISTS (SELECT 1 FROM @RequiredHistory r WHERE r.Id = h.MigrationId))
    ) OR OBJECT_ID(N'dbo.EmployeeSalaryRates') IS NOT NULL OR OBJECT_ID(N'dbo.Payrolls') IS NOT NULL
      OR OBJECT_ID(N'dbo.PayrollItems') IS NOT NULL
        THROW 51485, N'Baseline nằm ngoài trạng thái hỗ trợ. Dừng để đối chiếu schema và history.', 1;

    DECLARE @AlreadyApplied bit = CASE WHEN EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @MigrationId
    ) THEN 1 ELSE 0 END;
    DECLARE @Expected TABLE (ColumnName sysname, TypeName sysname, ByteLength smallint, ExpectedScale tinyint);
    INSERT INTO @Expected VALUES
        (N'RejectionReason', N'nvarchar', 2000, 0),
        (N'ReviewedAtUtc', N'datetime2', 8, 7),
        (N'ReviewedByUserId', N'uniqueidentifier', 16, 0);

    -- Kiểm tra các cột đã có trước khi bổ sung cột còn thiếu.
    IF EXISTS (
        SELECT 1 FROM @Expected e JOIN sys.columns c ON c.object_id = @LeaveObjectId AND c.name = e.ColumnName
        WHERE TYPE_NAME(c.user_type_id) <> e.TypeName OR c.max_length <> e.ByteLength OR c.scale <> e.ExpectedScale
           OR c.is_nullable <> 1 OR c.default_object_id <> 0 OR c.rule_object_id <> 0 OR c.is_computed <> 0
           OR c.is_identity <> 0 OR c.is_sparse <> 0 OR c.is_hidden <> 0 OR c.encryption_type IS NOT NULL
           OR (e.TypeName = N'nvarchar' AND c.collation_name <> CONVERT(sysname, DATABASEPROPERTYEX(DB_NAME(), N'Collation')))
    ) OR EXISTS (
        SELECT 1 FROM @Expected e JOIN sys.columns c ON c.object_id = @LeaveObjectId AND c.name = e.ColumnName
        WHERE EXISTS (SELECT 1 FROM sys.index_columns k WHERE k.object_id = c.object_id AND k.column_id = c.column_id)
           OR EXISTS (SELECT 1 FROM sys.foreign_key_columns k WHERE (k.parent_object_id = c.object_id AND k.parent_column_id = c.column_id)
                        OR (k.referenced_object_id = c.object_id AND k.referenced_column_id = c.column_id))
           OR EXISTS (SELECT 1 FROM sys.check_constraints k WHERE k.parent_object_id = c.object_id
                        AND (k.parent_column_id = c.column_id OR CHARINDEX(e.ColumnName, k.definition) > 0))
    )
        THROW 51486, N'Cột review hiện có khác định nghĩa migration. Dừng để audit.', 1;

    DECLARE @ExistingColumns int = (
        SELECT COUNT(*) FROM sys.columns c WHERE c.object_id = @LeaveObjectId AND EXISTS (SELECT 1 FROM @Expected e WHERE e.ColumnName = c.name)
    );

    IF @AlreadyApplied = 1 AND @ExistingColumns <> 3
        THROW 51487, N'History đã có nhưng thiếu cột review. Dừng để audit.', 1;

    IF @AlreadyApplied = 0
    BEGIN
        IF COL_LENGTH(N'dbo.LeaveRequests', N'RejectionReason') IS NULL
            ALTER TABLE dbo.LeaveRequests ADD RejectionReason nvarchar(1000) NULL;
        IF COL_LENGTH(N'dbo.LeaveRequests', N'ReviewedAtUtc') IS NULL
            ALTER TABLE dbo.LeaveRequests ADD ReviewedAtUtc datetime2(7) NULL;
        IF COL_LENGTH(N'dbo.LeaveRequests', N'ReviewedByUserId') IS NULL
            ALTER TABLE dbo.LeaveRequests ADD ReviewedByUserId uniqueidentifier NULL;

        IF EXISTS (
            SELECT 1 FROM @Expected e LEFT JOIN sys.columns c ON c.object_id = @LeaveObjectId AND c.name = e.ColumnName
            WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName OR c.max_length <> e.ByteLength
                OR c.scale <> e.ExpectedScale OR c.is_nullable <> 1 OR c.default_object_id <> 0
        )
            THROW 51488, N'Các cột review chưa khớp sau khi cập nhật.', 1;

        INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
        VALUES (@MigrationId, N'9.0.2');
    END;

    IF (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory WHERE MigrationId = @MigrationId AND ProductVersion = N'9.0.2') <> 1
        THROW 51489, N'Không xác minh được migration history sau cập nhật.', 1;

    COMMIT TRANSACTION;
    SELECT @MigrationId AS MigrationId, @ExistingColumns AS ColumnsBefore, @AlreadyApplied AS AlreadyApplied;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
