-- Migration #13: AddShiftChangeRequestReview (20261223143320_AddShiftChangeRequestReview)
-- Thêm 3 cột review (RejectionReason, ReviewedAtUtc, ReviewedByUserId) cho bảng dbo.ShiftChangeRequests.
-- Idempotent: có thể chạy lại nhiều lần an toàn trên database đã ở #12 hoặc #13.
DECLARE @ExpectedInstance sysname = NULL;
DECLARE @ExpectedDatabase sysname = NULL;

SET NOCOUNT ON;

IF @@TRANCOUNT <> 0
BEGIN
    RAISERROR(N'Hãy mở cửa sổ query mới không có transaction đang chạy.', 16, 1);
    RETURN;
END;

DECLARE @ActualInstance sysname = CONVERT(sysname, SERVERPROPERTY(N'ServerName'));
IF NULLIF(TRIM(@ExpectedInstance), N'') IS NULL OR NULLIF(TRIM(@ExpectedDatabase), N'') IS NULL
   OR DB_ID() <= 4
   OR @ActualInstance COLLATE Latin1_General_100_CI_AS <> @ExpectedInstance COLLATE Latin1_General_100_CI_AS
   OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
   OR DATABASEPROPERTYEX(DB_NAME(), N'Updateability') <> N'READ_WRITE'
    THROW 51850, N'Đích triển khai chưa được xác minh hoặc không thể ghi.', 1;

SET XACT_ABORT ON;
SET IMPLICIT_TRANSACTIONS OFF;
SET QUOTED_IDENTIFIER ON;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRShiftManagement:AddNotifications',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;
    IF COALESCE(@LockResult, -999) NOT IN (0, 1)
        THROW 51852, N'Không lấy được khóa triển khai database. Hãy kiểm tra phiên chạy SQL khác.', 1;

    DECLARE @Migration nvarchar(150) = N'20261223143320_AddShiftChangeRequestReview';
    DECLARE @Prereq nvarchar(150) = N'20261221022409_AddEmployeeAdminMessaging';
    DECLARE @ProductVersion nvarchar(32) = N'9.0.2';

    IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
        OR OBJECT_ID(N'dbo.ShiftChangeRequests', N'U') IS NULL
        THROW 51853, N'Thiếu bảng nền dbo.__EFMigrationsHistory hoặc dbo.ShiftChangeRequests.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @Prereq)
        THROW 51851, N'Thiếu migration nền #12 (20261221022409_AddEmployeeAdminMessaging). Hãy chạy UpdateTeamDatabase.sql.', 1;

    DECLARE @AlreadyApplied bit = CASE
        WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @Migration) THEN 1
        ELSE 0
    END;

    IF COL_LENGTH(N'dbo.ShiftChangeRequests', N'RejectionReason') IS NULL
        ALTER TABLE [dbo].[ShiftChangeRequests] ADD [RejectionReason] nvarchar(1000) NULL;

    IF COL_LENGTH(N'dbo.ShiftChangeRequests', N'ReviewedAtUtc') IS NULL
        ALTER TABLE [dbo].[ShiftChangeRequests] ADD [ReviewedAtUtc] datetime2(7) NULL;

    IF COL_LENGTH(N'dbo.ShiftChangeRequests', N'ReviewedByUserId') IS NULL
        ALTER TABLE [dbo].[ShiftChangeRequests] ADD [ReviewedByUserId] uniqueidentifier NULL;

    IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @Migration)
        INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
        VALUES (@Migration, @ProductVersion);

    IF (
        SELECT COUNT(*)
        FROM sys.columns c
        WHERE c.object_id = OBJECT_ID(N'dbo.ShiftChangeRequests', N'U')
          AND c.is_nullable = 1
          AND (
              (c.name = N'RejectionReason' AND TYPE_NAME(c.user_type_id) = N'nvarchar' AND c.max_length = 2000)
              OR (c.name = N'ReviewedAtUtc' AND TYPE_NAME(c.user_type_id) = N'datetime2' AND c.scale = 7)
              OR (c.name = N'ReviewedByUserId' AND TYPE_NAME(c.user_type_id) = N'uniqueidentifier')
          )
    ) <> 3
        THROW 51854, N'Hậu kiểm 3 cột review trên dbo.ShiftChangeRequests thất bại.', 1;

    COMMIT TRANSACTION;
    SELECT @Migration AS MigrationId, @AlreadyApplied AS AlreadyApplied, DB_NAME() AS DatabaseName;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
