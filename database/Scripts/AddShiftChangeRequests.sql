-- Đích do người triển khai xác nhận trong cửa sổ query trước khi chạy toàn bộ file.
-- Áp dụng trên baseline AddLeaveRequests đã đồng bộ. Xem quy trình backup trong database/updateSQL.txt.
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
DECLARE @DatabaseCollation sysname = CONVERT(sysname, DATABASEPROPERTYEX(DB_NAME(), N'Collation'));

IF NULLIF(TRIM(@ExpectedInstance), N'') IS NULL OR NULLIF(TRIM(@ExpectedDatabase), N'') IS NULL
    THROW 51400, N'Hãy điền @ExpectedInstance và @ExpectedDatabase đã xác minh trước khi chạy AddShiftChangeRequests.', 1;

IF @ActualInstance IS NULL OR DB_ID() <= 4
    OR @ActualInstance COLLATE Latin1_General_100_CI_AS <> @ExpectedInstance COLLATE Latin1_General_100_CI_AS
    OR DATALENGTH(@ActualInstance) <> DATALENGTH(@ExpectedInstance)
    OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
    OR DATALENGTH(DB_NAME()) <> DATALENGTH(@ExpectedDatabase)
BEGIN
    SET @Message = CONCAT(N'Đích không khớp. Kết nối hiện tại: ', @ActualInstance, N' / ', DB_NAME(), N'.');
    THROW 51401, @Message, 1;
END;

IF COALESCE(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'), 0) <> 1
    THROW 51402, N'Cần quyền VIEW DEFINITION trên database đích để đối chiếu đầy đủ metadata.', 1;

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

    -- Dùng cùng khóa triển khai với ReconcileMigrationHistory, AddNotifications, AddAttendance và AddLeaveRequests.
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRShiftManagement:AddNotifications',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;
    IF COALESCE(@LockResult, -999) NOT IN (0, 1)
        THROW 51403, N'Không lấy được khóa triển khai database. Hãy kiểm tra phiên chạy SQL khác.', 1;

    DECLARE @MigrationId nvarchar(150) = N'20261202090215_AddShiftChangeRequests';
    DECLARE @ProductVersion nvarchar(32) = N'9.0.2';
    DECLARE @ExpectedHistory TABLE (MigrationId nvarchar(150) PRIMARY KEY);
    INSERT INTO @ExpectedHistory VALUES
        (N'20261102064120_InitialAuthentication'),
        (N'20261107083846_AddShiftManagement'),
        (N'20261117041914_AddEmployeeProfiles'),
        (N'20261201064335_AddNotifications'),
        (N'20261201133748_AddAttendance'),
        (N'20261202021603_AddLeaveRequests');

    DECLARE @Tables TABLE (TableName sysname PRIMARY KEY, ObjectId int NULL);
    INSERT INTO @Tables (TableName) VALUES
        (N'__EFMigrationsHistory'), (N'Users'), (N'RefreshTokens'), (N'Shifts'),
        (N'ShiftAssignments'), (N'EmployeeProfiles'), (N'Notifications'), (N'Attendances'), (N'LeaveRequests'), (N'ShiftChangeRequests');

    IF EXISTS (
        SELECT 1 FROM sys.objects
        WHERE name = N'ShiftChangeRequests' AND (schema_id <> SCHEMA_ID(N'dbo') OR type <> N'U')
    )
        THROW 51404, N'Tên ShiftChangeRequests đã được dùng cho đối tượng khác ngoài bảng dbo.ShiftChangeRequests.', 1;

    -- Độ dài lấy theo byte từ sys.columns. Cột nvarchar dùng hai byte cho mỗi đơn vị độ dài.
    DECLARE @Columns TABLE (
        TableName sysname NOT NULL, ColumnName sysname NOT NULL, TypeName sysname NOT NULL,
        MaxLength smallint NOT NULL, Scale tinyint NOT NULL, IsNullable bit NOT NULL,
        PRIMARY KEY (TableName, ColumnName)
    );
    INSERT INTO @Columns
    SELECT t.TableName, c.ColumnName, c.TypeName, c.MaxLength, c.Scale, c.IsNullable
    FROM @Tables AS t
    CROSS JOIN (VALUES
        (N'Id', N'uniqueidentifier', 16, 0, 0),
        (N'CreatedAt', N'datetime2', 8, 7, 0), (N'UpdatedAt', N'datetime2', 8, 7, 1),
        (N'CreatedBy', N'nvarchar', -1, 0, 1), (N'UpdatedBy', N'nvarchar', -1, 0, 1)
    ) AS c(ColumnName, TypeName, MaxLength, Scale, IsNullable)
    WHERE t.TableName NOT IN (N'__EFMigrationsHistory', N'Attendances', N'LeaveRequests', N'ShiftChangeRequests');

    INSERT INTO @Columns VALUES
        (N'__EFMigrationsHistory', N'MigrationId', N'nvarchar', 300, 0, 0),
        (N'__EFMigrationsHistory', N'ProductVersion', N'nvarchar', 64, 0, 0),
        (N'Users', N'FullName', N'nvarchar', 400, 0, 0),
        (N'Users', N'Email', N'nvarchar', 512, 0, 0),
        (N'Users', N'PasswordHash', N'nvarchar', -1, 0, 0),
        (N'Users', N'Role', N'nvarchar', 100, 0, 0),
        (N'Users', N'Status', N'nvarchar', 100, 0, 0),
        (N'Users', N'PhoneNumber', N'nvarchar', 40, 0, 1),
        (N'Users', N'LastLoginAt', N'datetime2', 8, 7, 1),
        (N'RefreshTokens', N'TokenHash', N'nvarchar', 256, 0, 0),
        (N'RefreshTokens', N'ExpiryDate', N'datetime2', 8, 7, 0),
        (N'RefreshTokens', N'IsRevoked', N'bit', 1, 0, 0),
        (N'RefreshTokens', N'RevokedAt', N'datetime2', 8, 7, 1),
        (N'RefreshTokens', N'UserId', N'uniqueidentifier', 16, 0, 0),
        (N'Shifts', N'Name', N'nvarchar', 200, 0, 0),
        (N'Shifts', N'StartTime', N'time', 3, 0, 0),
        (N'Shifts', N'EndTime', N'time', 3, 0, 0),
        (N'Shifts', N'MinEmployees', N'int', 4, 0, 0),
        (N'Shifts', N'MaxEmployees', N'int', 4, 0, 0),
        (N'ShiftAssignments', N'ShiftId', N'uniqueidentifier', 16, 0, 0),
        (N'ShiftAssignments', N'EmployeeId', N'uniqueidentifier', 16, 0, 0),
        (N'ShiftAssignments', N'WorkDate', N'date', 3, 0, 0),
        (N'EmployeeProfiles', N'UserId', N'uniqueidentifier', 16, 0, 1),
        (N'EmployeeProfiles', N'EmployeeCode', N'nvarchar', 48, 0, 0),
        (N'EmployeeProfiles', N'FullName', N'nvarchar', 400, 0, 0),
        (N'EmployeeProfiles', N'PhoneNumber', N'nvarchar', 40, 0, 0),
        (N'EmployeeProfiles', N'DateOfBirth', N'date', 3, 0, 0),
        (N'EmployeeProfiles', N'Position', N'nvarchar', 200, 0, 0),
        (N'EmployeeProfiles', N'Department', N'nvarchar', 200, 0, 0),
        (N'EmployeeProfiles', N'Email', N'nvarchar', 512, 0, 1),
        (N'EmployeeProfiles', N'Address', N'nvarchar', 600, 0, 1),
        (N'EmployeeProfiles', N'JoinedOn', N'date', 3, 0, 1),
        (N'EmployeeProfiles', N'Notes', N'nvarchar', 4000, 0, 1),
        (N'EmployeeProfiles', N'Status', N'nvarchar', 60, 0, 0),
        (N'Notifications', N'UserId', N'uniqueidentifier', 16, 0, 0),
        (N'Notifications', N'Title', N'nvarchar', 300, 0, 0),
        (N'Notifications', N'Message', N'nvarchar', 2000, 0, 0),
        (N'Notifications', N'Type', N'nvarchar', 60, 0, 0),
        (N'Notifications', N'ShiftName', N'nvarchar', 200, 0, 0),
        (N'Notifications', N'WorkDate', N'date', 3, 0, 0),
        (N'Notifications', N'StartTime', N'time', 3, 0, 0),
        (N'Notifications', N'EndTime', N'time', 3, 0, 0),
        (N'Notifications', N'IsRead', N'bit', 1, 0, 0),
        (N'Notifications', N'ReadAt', N'datetime2', 8, 7, 1),
        (N'Attendances', N'Id', N'uniqueidentifier', 16, 0, 0),
        (N'Attendances', N'UserId', N'uniqueidentifier', 16, 0, 0),
        (N'Attendances', N'OriginalShiftAssignmentId', N'uniqueidentifier', 16, 0, 0),
        (N'Attendances', N'ShiftAssignmentId', N'uniqueidentifier', 16, 0, 1),
        (N'Attendances', N'WorkDate', N'date', 3, 0, 0),
        (N'Attendances', N'ShiftName', N'nvarchar', 200, 0, 0),
        (N'Attendances', N'ScheduledStartUtc', N'datetime2', 8, 7, 0),
        (N'Attendances', N'ScheduledEndUtc', N'datetime2', 8, 7, 0),
        (N'Attendances', N'CheckedInAtUtc', N'datetime2', 8, 7, 0),
        (N'Attendances', N'CheckedOutAtUtc', N'datetime2', 8, 7, 1),
        (N'Attendances', N'ActualWorkingMinutes', N'int', 4, 0, 1),
        (N'Attendances', N'CreatedAt', N'datetime2', 8, 7, 0),
        (N'Attendances', N'UpdatedAt', N'datetime2', 8, 7, 1),
        (N'Attendances', N'CreatedBy', N'nvarchar', 72, 0, 1),
        (N'Attendances', N'UpdatedBy', N'nvarchar', 72, 0, 1),
        (N'LeaveRequests', N'Id', N'uniqueidentifier', 16, 0, 0),
        (N'LeaveRequests', N'UserId', N'uniqueidentifier', 16, 0, 0),
        (N'LeaveRequests', N'StartTimeUtc', N'datetime2', 8, 7, 0),
        (N'LeaveRequests', N'EndTimeUtc', N'datetime2', 8, 7, 0),
        (N'LeaveRequests', N'Reason', N'nvarchar', 2000, 0, 0),
        (N'LeaveRequests', N'Status', N'nvarchar', 32, 0, 0),
        (N'LeaveRequests', N'CreatedAt', N'datetime2', 8, 7, 0),
        (N'LeaveRequests', N'UpdatedAt', N'datetime2', 8, 7, 1),
        (N'LeaveRequests', N'CreatedBy', N'nvarchar', 72, 0, 1),
        (N'LeaveRequests', N'UpdatedBy', N'nvarchar', 72, 0, 1),
        (N'ShiftChangeRequests', N'Id', N'uniqueidentifier', 16, 0, 0),
        (N'ShiftChangeRequests', N'UserId', N'uniqueidentifier', 16, 0, 0),
        (N'ShiftChangeRequests', N'OriginalShiftAssignmentId', N'uniqueidentifier', 16, 0, 0),
        (N'ShiftChangeRequests', N'ShiftAssignmentId', N'uniqueidentifier', 16, 0, 1),
        (N'ShiftChangeRequests', N'WorkDate', N'date', 3, 0, 0),
        (N'ShiftChangeRequests', N'ShiftName', N'nvarchar', 200, 0, 0),
        (N'ShiftChangeRequests', N'ScheduledStartUtc', N'datetime2', 8, 7, 0),
        (N'ShiftChangeRequests', N'ScheduledEndUtc', N'datetime2', 8, 7, 0),
        (N'ShiftChangeRequests', N'Reason', N'nvarchar', 2000, 0, 0),
        (N'ShiftChangeRequests', N'Status', N'nvarchar', 32, 0, 0),
        (N'ShiftChangeRequests', N'CreatedAt', N'datetime2', 8, 7, 0),
        (N'ShiftChangeRequests', N'UpdatedAt', N'datetime2', 8, 7, 1),
        (N'ShiftChangeRequests', N'CreatedBy', N'nvarchar', 72, 0, 1),
        (N'ShiftChangeRequests', N'UpdatedBy', N'nvarchar', 72, 0, 1);

    DECLARE @Indexes TABLE (
        TableName sysname NOT NULL, IndexName sysname PRIMARY KEY, IsPrimaryKey bit NOT NULL,
        IsUnique bit NOT NULL, FilterExpression nvarchar(100) NOT NULL
    );
    INSERT INTO @Indexes
    SELECT TableName, CONCAT(N'PK_', TableName), 1, 1, N'' FROM @Tables;
    INSERT INTO @Indexes VALUES
        (N'Users', N'IX_Users_Email', 0, 1, N''),
        (N'RefreshTokens', N'IX_RefreshTokens_TokenHash', 0, 1, N''),
        (N'RefreshTokens', N'IX_RefreshTokens_UserId', 0, 0, N''),
        (N'Shifts', N'IX_Shifts_Name', 0, 1, N''),
        (N'ShiftAssignments', N'IX_ShiftAssignments_EmployeeId', 0, 0, N''),
        (N'ShiftAssignments', N'IX_ShiftAssignments_ShiftId_WorkDate', 0, 0, N''),
        (N'EmployeeProfiles', N'IX_EmployeeProfiles_EmployeeCode', 0, 1, N''),
        (N'EmployeeProfiles', N'IX_EmployeeProfiles_UserId', 0, 1, N'UserIdISNOTNULL'),
        (N'Notifications', N'IX_Notifications_UserId_CreatedAt_Id', 0, 0, N''),
        (N'Notifications', N'IX_Notifications_UserId_Unread', 0, 0, N'IsRead=0'),
        (N'Attendances', N'IX_Attendances_OriginalShiftAssignmentId', 0, 1, N''),
        (N'Attendances', N'IX_Attendances_ShiftAssignmentId', 0, 0, N''),
        (N'Attendances', N'IX_Attendances_UserId_CheckedInAtUtc_Id', 0, 0, N''),
        (N'Attendances', N'IX_Attendances_UserId_Open', 0, 1, N'CheckedOutAtUtcISNULL'),
        (N'LeaveRequests', N'IX_LeaveRequests_UserId_CreatedAt_Id', 0, 0, N''),
        (N'LeaveRequests', N'IX_LeaveRequests_UserId_Status_StartTimeUtc', 0, 0, N''),
        (N'ShiftChangeRequests', N'IX_ShiftChangeRequests_OriginalShiftAssignmentId_Active', 0, 1, N'ShiftChangeRequestActiveFilter'),
        (N'ShiftChangeRequests', N'IX_ShiftChangeRequests_ShiftAssignmentId', 0, 0, N''),
        (N'ShiftChangeRequests', N'IX_ShiftChangeRequests_UserId_CreatedAt_Id', 0, 0, N'');

    DECLARE @IndexKeys TABLE (
        IndexName sysname NOT NULL, KeyOrder tinyint NOT NULL, ColumnName sysname NOT NULL,
        IsDescending bit NOT NULL, IsIncluded bit NOT NULL DEFAULT 0,
        PRIMARY KEY (IndexName, KeyOrder, ColumnName)
    );
    INSERT INTO @IndexKeys (IndexName, KeyOrder, ColumnName, IsDescending)
    SELECT IndexName, 1, CASE WHEN TableName = N'__EFMigrationsHistory' THEN N'MigrationId' ELSE N'Id' END, 0
    FROM @Indexes WHERE IsPrimaryKey = 1;
    INSERT INTO @IndexKeys (IndexName, KeyOrder, ColumnName, IsDescending) VALUES
        (N'IX_Users_Email', 1, N'Email', 0),
        (N'IX_RefreshTokens_TokenHash', 1, N'TokenHash', 0),
        (N'IX_RefreshTokens_UserId', 1, N'UserId', 0),
        (N'IX_Shifts_Name', 1, N'Name', 0),
        (N'IX_ShiftAssignments_EmployeeId', 1, N'EmployeeId', 0),
        (N'IX_ShiftAssignments_ShiftId_WorkDate', 1, N'ShiftId', 0),
        (N'IX_ShiftAssignments_ShiftId_WorkDate', 2, N'WorkDate', 0),
        (N'IX_EmployeeProfiles_EmployeeCode', 1, N'EmployeeCode', 0),
        (N'IX_EmployeeProfiles_UserId', 1, N'UserId', 0),
        (N'IX_Notifications_UserId_CreatedAt_Id', 1, N'UserId', 0),
        (N'IX_Notifications_UserId_CreatedAt_Id', 2, N'CreatedAt', 1),
        (N'IX_Notifications_UserId_CreatedAt_Id', 3, N'Id', 1),
        (N'IX_Notifications_UserId_Unread', 1, N'UserId', 0),
        (N'IX_Attendances_OriginalShiftAssignmentId', 1, N'OriginalShiftAssignmentId', 0),
        (N'IX_Attendances_ShiftAssignmentId', 1, N'ShiftAssignmentId', 0),
        (N'IX_Attendances_UserId_CheckedInAtUtc_Id', 1, N'UserId', 0),
        (N'IX_Attendances_UserId_CheckedInAtUtc_Id', 2, N'CheckedInAtUtc', 1),
        (N'IX_Attendances_UserId_CheckedInAtUtc_Id', 3, N'Id', 1),
        (N'IX_Attendances_UserId_Open', 1, N'UserId', 0),
        (N'IX_LeaveRequests_UserId_CreatedAt_Id', 1, N'UserId', 0),
        (N'IX_LeaveRequests_UserId_CreatedAt_Id', 2, N'CreatedAt', 1),
        (N'IX_LeaveRequests_UserId_CreatedAt_Id', 3, N'Id', 1),
        (N'IX_LeaveRequests_UserId_Status_StartTimeUtc', 1, N'UserId', 0),
        (N'IX_LeaveRequests_UserId_Status_StartTimeUtc', 2, N'Status', 0),
        (N'IX_LeaveRequests_UserId_Status_StartTimeUtc', 3, N'StartTimeUtc', 0),
        (N'IX_ShiftChangeRequests_OriginalShiftAssignmentId_Active', 1, N'OriginalShiftAssignmentId', 0),
        (N'IX_ShiftChangeRequests_ShiftAssignmentId', 1, N'ShiftAssignmentId', 0),
        (N'IX_ShiftChangeRequests_UserId_CreatedAt_Id', 1, N'UserId', 0),
        (N'IX_ShiftChangeRequests_UserId_CreatedAt_Id', 2, N'CreatedAt', 1),
        (N'IX_ShiftChangeRequests_UserId_CreatedAt_Id', 3, N'Id', 1);
    INSERT INTO @IndexKeys VALUES (N'IX_LeaveRequests_UserId_Status_StartTimeUtc', 0, N'EndTimeUtc', 0, 1);

    DECLARE @ForeignKeys TABLE (
        TableName sysname, ForeignKeyName sysname, ColumnName sysname, TargetTable sysname, DeleteAction tinyint
    );
    INSERT INTO @ForeignKeys VALUES
        (N'RefreshTokens', N'FK_RefreshTokens_Users_UserId', N'UserId', N'Users', 1),
        (N'ShiftAssignments', N'FK_ShiftAssignments_Shifts_ShiftId', N'ShiftId', N'Shifts', 0),
        (N'ShiftAssignments', N'FK_ShiftAssignments_Users_EmployeeId', N'EmployeeId', N'Users', 0),
        (N'EmployeeProfiles', N'FK_EmployeeProfiles_Users_UserId', N'UserId', N'Users', 0),
        (N'Notifications', N'FK_Notifications_Users_UserId', N'UserId', N'Users', 0),
        (N'Attendances', N'FK_Attendances_Users_UserId', N'UserId', N'Users', 0),
        (N'Attendances', N'FK_Attendances_ShiftAssignments_ShiftAssignmentId', N'ShiftAssignmentId', N'ShiftAssignments', 2),
        (N'LeaveRequests', N'FK_LeaveRequests_Users_UserId', N'UserId', N'Users', 0),
        (N'ShiftChangeRequests', N'FK_ShiftChangeRequests_Users_UserId', N'UserId', N'Users', 0),
        (N'ShiftChangeRequests', N'FK_ShiftChangeRequests_ShiftAssignments_ShiftAssignmentId', N'ShiftAssignmentId', N'ShiftAssignments', 2);

    -- Dùng SQL Server chuẩn hóa CHECK, DEFAULT và filter trong bảng tạm của batch con.
    -- So sánh nguyên văn metadata để giữ dấu ngoặc có ý nghĩa và chữ hoa của Status.
    DECLARE @Definitions TABLE (ConstraintName sysname PRIMARY KEY, Definition nvarchar(max) NOT NULL);
    INSERT INTO @Definitions (ConstraintName, Definition)
    EXEC sys.sp_executesql N'
        CREATE TABLE #HRShiftManagementShiftChangeTemplate (
            [MinEmployees] int NOT NULL, [MaxEmployees] int NOT NULL,
            [StartTime] time(0) NOT NULL, [EndTime] time(0) NOT NULL,
            [Type] nvarchar(30) NOT NULL, [IsRead] bit NOT NULL, [ReadAt] datetime2 NULL,
            [ScheduledStartUtc] datetime2 NOT NULL, [ScheduledEndUtc] datetime2 NOT NULL,
            [CheckedInAtUtc] datetime2 NOT NULL, [CheckedOutAtUtc] datetime2 NULL, [ActualWorkingMinutes] int NULL,
            [ShiftAssignmentId] uniqueidentifier NULL, [OriginalShiftAssignmentId] uniqueidentifier NOT NULL,
            [StartTimeUtc] datetime2(7) NOT NULL, [EndTimeUtc] datetime2(7) NOT NULL,
            [Status] nvarchar(16) COLLATE DATABASE_DEFAULT NOT NULL DEFAULT N''Pending'',
            CHECK ([MinEmployees] >= 1 AND [MaxEmployees] >= [MinEmployees]),
            CHECK ([StartTime] <> [EndTime]),
            CHECK ([Type] IN (''ShiftAssigned'', ''ShiftUpdated'')),
            CHECK (([IsRead] = 0 AND [ReadAt] IS NULL) OR ([IsRead] = 1 AND [ReadAt] IS NOT NULL)),
            CHECK ([ScheduledEndUtc] > [ScheduledStartUtc]),
            CHECK ([CheckedOutAtUtc] IS NULL OR [CheckedOutAtUtc] >= [CheckedInAtUtc]),
            CHECK ([ActualWorkingMinutes] IS NULL OR [ActualWorkingMinutes] >= 0),
            CHECK (([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR
                   ([CheckedOutAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL)),
            CHECK ([ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId]),
            CHECK (([Status] COLLATE Latin1_General_100_BIN2 = N''Pending'' AND DATALENGTH([Status]) = 14) OR ([Status] COLLATE Latin1_General_100_BIN2 IN (N''Approved'', N''Rejected'') AND DATALENGTH([Status]) = 16)),
            CHECK ([EndTimeUtc] > [StartTimeUtc])
        );
        CREATE UNIQUE INDEX [IX_ShiftChangeRequestActiveFilter]
        ON #HRShiftManagementShiftChangeTemplate ([OriginalShiftAssignmentId])
        WHERE [Status] IN (N''Pending'', N''Approved'');

        SELECT CASE
            WHEN CHARINDEX(N''[MinEmployees]'', definition) > 0 THEN N''CK_Shifts_Employees''
            WHEN CHARINDEX(N''[StartTime]'', definition) > 0 THEN N''CK_Shifts_Time''
            WHEN CHARINDEX(N''[Type]'', definition) > 0 THEN N''CK_Notifications_Type''
            WHEN CHARINDEX(N''[IsRead]'', definition) > 0 THEN N''CK_Notifications_ReadState''
            WHEN CHARINDEX(N''[ScheduledEndUtc]'', definition) > 0 THEN N''CK_Attendances_ScheduledTime''
            WHEN CHARINDEX(N''[CheckedInAtUtc]'', definition) > 0 THEN N''CK_Attendances_CheckedOutAt''
            WHEN CHARINDEX(N''[CheckedOutAtUtc]'', definition) > 0 THEN N''CK_Attendances_CheckOutState''
            WHEN CHARINDEX(N''[ActualWorkingMinutes]'', definition) > 0 THEN N''CK_Attendances_ActualWorkingMinutes''
            WHEN CHARINDEX(N''[OriginalShiftAssignmentId]'', definition) > 0 THEN N''CK_Attendances_ShiftAssignment''
            WHEN CHARINDEX(N''[Status]'', definition) > 0 THEN N''CK_LeaveRequests_Status''
            WHEN CHARINDEX(N''[EndTimeUtc]'', definition) > 0 THEN N''CK_LeaveRequests_TimeRange''
        END, definition
        FROM tempdb.sys.check_constraints
        WHERE parent_object_id = OBJECT_ID(N''tempdb..#HRShiftManagementShiftChangeTemplate'')
        UNION ALL
        SELECT N''DEFAULT_LeaveRequests_Status'', definition FROM tempdb.sys.default_constraints
        WHERE parent_object_id = OBJECT_ID(N''tempdb..#HRShiftManagementShiftChangeTemplate'')
        UNION ALL
        SELECT N''ShiftChangeRequestActiveFilter'', filter_definition FROM tempdb.sys.indexes
        WHERE object_id = OBJECT_ID(N''tempdb..#HRShiftManagementShiftChangeTemplate'')
            AND name = N''IX_ShiftChangeRequestActiveFilter'';';

    DECLARE @ExpectedChecks TABLE (
        ConstraintName sysname PRIMARY KEY, TableName sysname NOT NULL, TemplateName sysname NULL
    );
    INSERT INTO @ExpectedChecks (ConstraintName, TableName) VALUES
        (N'CK_Shifts_Employees', N'Shifts'),
        (N'CK_Shifts_Time', N'Shifts'),
        (N'CK_Notifications_Type', N'Notifications'),
        (N'CK_Notifications_ReadState', N'Notifications'),
        (N'CK_Attendances_ScheduledTime', N'Attendances'),
        (N'CK_Attendances_CheckedOutAt', N'Attendances'),
        (N'CK_Attendances_CheckOutState', N'Attendances'),
        (N'CK_Attendances_ActualWorkingMinutes', N'Attendances'),
        (N'CK_Attendances_ShiftAssignment', N'Attendances'),
        (N'CK_LeaveRequests_Status', N'LeaveRequests'),
        (N'CK_LeaveRequests_TimeRange', N'LeaveRequests');
    INSERT INTO @ExpectedChecks VALUES
        (N'CK_ShiftChangeRequests_ScheduledTime', N'ShiftChangeRequests', N'CK_Attendances_ScheduledTime'),
        (N'CK_ShiftChangeRequests_ShiftAssignment', N'ShiftChangeRequests', N'CK_Attendances_ShiftAssignment'),
        (N'CK_ShiftChangeRequests_Status', N'ShiftChangeRequests', N'CK_LeaveRequests_Status');

    DECLARE @ExpectedStatusDefault nvarchar(max) =
        (SELECT Definition FROM @Definitions WHERE ConstraintName = N'DEFAULT_LeaveRequests_Status');
    DECLARE @ExpectedActiveFilter nvarchar(max) =
        (SELECT Definition FROM @Definitions WHERE ConstraintName = N'ShiftChangeRequestActiveFilter');
    IF @ExpectedStatusDefault IS NULL OR @ExpectedActiveFilter IS NULL
        OR (SELECT COUNT(*) FROM @Definitions) <> (SELECT COUNT(*) + 2 FROM @ExpectedChecks WHERE TemplateName IS NULL)
        THROW 51405, N'Không lấy được đầy đủ định nghĩa chuẩn cho CHECK, DEFAULT và filtered index.', 1;

    DECLARE @History TABLE (
        MigrationId nvarchar(150) COLLATE Latin1_General_100_BIN2 PRIMARY KEY,
        ProductVersion nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL
    );
    DECLARE @ShiftChangeRequestId int;
    DECLARE @HasShiftChangeRequestHistory bit;
    DECLARE @Applied bit = 0;

    -- Một quy trình xác minh dùng chung cho baseline, sau triển khai và khi chạy lại.
    WHILE 1 = 1
    BEGIN
        SET @Message = NULL;
        UPDATE @Tables SET ObjectId = OBJECT_ID(N'dbo.' + QUOTENAME(TableName), N'U');

        SELECT TOP (1) @Message = CONCAT(N'Thiếu bảng nền dbo.', TableName, N'.')
        FROM @Tables
        WHERE ObjectId IS NULL AND TableName <> N'ShiftChangeRequests'
        ORDER BY TableName;
        IF @Message IS NOT NULL
            THROW 51406, @Message, 1;

        -- Khóa bảng lịch sử đến cuối transaction để tránh ghi đồng thời ngoài bộ script.
        DELETE FROM @History;
        INSERT INTO @History (MigrationId, ProductVersion)
        EXEC sys.sp_executesql N'
            SELECT MigrationId, ProductVersion FROM dbo.__EFMigrationsHistory WITH (TABLOCKX, HOLDLOCK);';

        SELECT TOP (1) @Message = CONCAT(N'Migration ngoài baseline của script: ', h.MigrationId, N'.')
        FROM @History AS h
        WHERE (h.MigrationId <> @MigrationId COLLATE Latin1_General_100_BIN2 OR DATALENGTH(h.MigrationId) <> DATALENGTH(@MigrationId))
            AND NOT EXISTS (
                SELECT 1 FROM @ExpectedHistory AS e
                WHERE e.MigrationId COLLATE Latin1_General_100_BIN2 = h.MigrationId
                    AND DATALENGTH(e.MigrationId) = DATALENGTH(h.MigrationId)
            )
        ORDER BY h.MigrationId;
        IF @Message IS NOT NULL
            THROW 51407, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'Thiếu migration nền ', e.MigrationId, N'. Đối chiếu theo database/updateSQL.txt.')
        FROM @ExpectedHistory AS e
        WHERE NOT EXISTS (SELECT 1 FROM @History AS h WHERE h.MigrationId = e.MigrationId COLLATE Latin1_General_100_BIN2)
        ORDER BY e.MigrationId;
        IF @Message IS NOT NULL
            THROW 51408, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'ProductVersion không khớp cho ', MigrationId, N': ', ProductVersion,
            N'. Kỳ vọng ', @ProductVersion, N'.')
        FROM @History
        WHERE ProductVersion <> @ProductVersion COLLATE Latin1_General_100_BIN2
            OR DATALENGTH(ProductVersion) <> DATALENGTH(@ProductVersion)
        ORDER BY MigrationId;
        IF @Message IS NOT NULL
            THROW 51409, @Message, 1;

        SELECT @ShiftChangeRequestId = ObjectId FROM @Tables WHERE TableName = N'ShiftChangeRequests';
        SET @HasShiftChangeRequestHistory = CASE WHEN EXISTS (
            SELECT 1 FROM @History WHERE MigrationId = @MigrationId COLLATE Latin1_General_100_BIN2
        ) THEN 1 ELSE 0 END;

        IF @ShiftChangeRequestId IS NOT NULL AND @HasShiftChangeRequestHistory = 0
            THROW 51410, N'dbo.ShiftChangeRequests đã tồn tại nhưng thiếu AddShiftChangeRequests trong lịch sử. Cần audit riêng.', 1;
        IF @ShiftChangeRequestId IS NULL AND @HasShiftChangeRequestHistory = 1
            THROW 51411, N'Lịch sử đã có AddShiftChangeRequests nhưng thiếu bảng dbo.ShiftChangeRequests. Cần audit riêng.', 1;


        SELECT TOP (1) @Message = CONCAT(N'Cột dbo.', e.TableName, N'.', e.ColumnName,
            N' bị thiếu hoặc không khớp kiểu, độ dài, nullability hoặc DEFAULT của EF Core.')
        FROM @Columns AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN sys.columns AS c ON c.object_id = t.ObjectId AND c.name = e.ColumnName
        LEFT JOIN sys.default_constraints AS d ON d.object_id = c.default_object_id
        CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
            LOWER(COALESCE(d.definition, N'')), N' ', N''), N'[', N''), N']', N''), N'(', N''), N')', N'')))
            AS defaults(Expression)
        WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName
            OR c.max_length <> e.MaxLength OR c.scale <> e.Scale OR c.is_nullable <> e.IsNullable
            OR c.precision <> CASE e.TypeName
                WHEN N'datetime2' THEN 27 WHEN N'date' THEN 10 WHEN N'time' THEN 8
                WHEN N'int' THEN 10 WHEN N'bit' THEN 1 ELSE 0 END
            OR c.is_identity = 1 OR c.is_computed = 1 OR c.generated_always_type <> 0
            OR c.is_hidden = 1 OR c.is_sparse = 1 OR c.is_rowguidcol = 1 OR c.is_filestream = 1 OR c.rule_object_id <> 0
            OR c.is_masked = 1 OR c.encryption_type IS NOT NULL
            OR (e.TypeName = N'nvarchar' AND COALESCE(c.collation_name, N'') <> @DatabaseCollation)
            OR (e.ColumnName IN (N'IsRevoked', N'IsRead') AND defaults.Expression NOT IN (N'0', N'convertbit,0', N'cast0asbit'))
            OR (e.TableName IN (N'LeaveRequests', N'ShiftChangeRequests') AND e.ColumnName = N'Status'
                AND (d.object_id IS NULL
                     OR d.definition COLLATE Latin1_General_100_BIN2 <> @ExpectedStatusDefault COLLATE Latin1_General_100_BIN2
                     OR DATALENGTH(d.definition) <> DATALENGTH(@ExpectedStatusDefault)))
            OR (e.ColumnName NOT IN (N'IsRevoked', N'IsRead')
                AND NOT (e.TableName IN (N'LeaveRequests', N'ShiftChangeRequests') AND e.ColumnName = N'Status') AND c.default_object_id <> 0)
        ORDER BY e.TableName, e.ColumnName;
        IF @Message IS NOT NULL
            THROW 51412, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'Cột ngoài thiết kế tại dbo.', t.TableName, N'.', c.name, N'.')
        FROM @Tables AS t
        JOIN sys.columns AS c ON c.object_id = t.ObjectId
        WHERE NOT EXISTS (SELECT 1 FROM @Columns AS e WHERE e.TableName = t.TableName AND e.ColumnName = c.name)
        ORDER BY t.TableName, c.column_id;
        IF @Message IS NOT NULL
            THROW 51413, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'PK hoặc index thiếu hay khác thiết kế tại dbo.',
            e.TableName, N'.', e.IndexName, N'.')
        FROM @Indexes AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN sys.indexes AS i ON i.object_id = t.ObjectId AND i.name = e.IndexName
        CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
            COALESCE(i.filter_definition, N''), N' ', N''), N'[', N''), N']', N''), N'(', N''), N')', N'')))
            AS filter(Expression)
        OUTER APPLY (
            SELECT COUNT(*) AS TotalKeys, COUNT(k.ColumnName) AS MatchingKeys
            FROM sys.index_columns AS ic
            JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            LEFT JOIN @IndexKeys AS k ON k.IndexName = e.IndexName AND k.KeyOrder = ic.key_ordinal
                AND k.ColumnName = c.name AND k.IsDescending = ic.is_descending_key AND k.IsIncluded = ic.is_included_column
            WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id
        ) AS indexKeys
        WHERE i.index_id IS NULL OR i.is_primary_key <> e.IsPrimaryKey OR i.is_unique <> e.IsUnique
            OR i.type <> CASE WHEN e.IsPrimaryKey = 1 THEN 1 ELSE 2 END
            OR i.is_disabled = 1 OR i.is_hypothetical = 1 OR i.ignore_dup_key = 1
            OR (e.IsPrimaryKey = 1 AND NOT EXISTS (
                SELECT 1 FROM sys.key_constraints AS pk WHERE pk.parent_object_id = t.ObjectId
                    AND pk.type = N'PK' AND pk.name = e.IndexName AND pk.unique_index_id = i.index_id
            ))
            OR i.is_unique_constraint = 1 OR i.has_filter <> CASE WHEN e.FilterExpression = N'' THEN 0 ELSE 1 END
            OR (e.FilterExpression = N'ShiftChangeRequestActiveFilter'
                AND (i.filter_definition IS NULL
                     OR i.filter_definition COLLATE Latin1_General_100_BIN2 <> @ExpectedActiveFilter COLLATE Latin1_General_100_BIN2
                     OR DATALENGTH(i.filter_definition) <> DATALENGTH(@ExpectedActiveFilter)))
            OR (e.FilterExpression <> N'ShiftChangeRequestActiveFilter' AND UPPER(filter.Expression) <> UPPER(e.FilterExpression))
            OR indexKeys.TotalKeys <> indexKeys.MatchingKeys
            OR indexKeys.MatchingKeys <> (SELECT COUNT(*) FROM @IndexKeys AS k WHERE k.IndexName = e.IndexName)
        ORDER BY e.TableName, e.IndexName;
        IF @Message IS NOT NULL
            THROW 51414, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'FK thiếu hay khác thiết kế tại dbo.', e.TableName, N'.', e.ForeignKeyName, N'.')
        FROM @ForeignKeys AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        JOIN @Tables AS target ON target.TableName = e.TargetTable
        LEFT JOIN sys.foreign_keys AS f ON f.parent_object_id = t.ObjectId AND f.name = e.ForeignKeyName
        WHERE f.object_id IS NULL OR f.referenced_object_id <> target.ObjectId
            OR NOT EXISTS (
                SELECT 1 FROM sys.indexes AS targetPk WHERE targetPk.object_id = target.ObjectId
                    AND targetPk.index_id = f.key_index_id AND targetPk.is_primary_key = 1
            )
            OR f.delete_referential_action <> e.DeleteAction OR f.update_referential_action <> 0
            OR f.is_disabled = 1 OR f.is_not_trusted = 1 OR f.is_not_for_replication = 1
            OR (SELECT COUNT(*) FROM sys.foreign_key_columns WHERE constraint_object_id = f.object_id) <> 1
            OR NOT EXISTS (
                SELECT 1 FROM sys.foreign_key_columns AS fc
                JOIN sys.columns AS source ON source.object_id = fc.parent_object_id AND source.column_id = fc.parent_column_id
                JOIN sys.columns AS referenced ON referenced.object_id = fc.referenced_object_id AND referenced.column_id = fc.referenced_column_id
                WHERE fc.constraint_object_id = f.object_id AND source.name = e.ColumnName AND referenced.name = N'Id'
            )
        ORDER BY e.TableName, e.ForeignKeyName;
        IF @Message IS NOT NULL
            THROW 51415, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'CHECK constraint thiếu hay khác thiết kế tại dbo.', t.TableName, N'.', e.ConstraintName, N'.')
        FROM @ExpectedChecks AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN @Definitions AS definition ON definition.ConstraintName = COALESCE(e.TemplateName, e.ConstraintName)
        LEFT JOIN sys.check_constraints AS c ON c.parent_object_id = t.ObjectId AND c.name = e.ConstraintName
        WHERE c.object_id IS NULL OR definition.Definition IS NULL
            OR c.definition COLLATE Latin1_General_100_BIN2 <> definition.Definition COLLATE Latin1_General_100_BIN2
            OR DATALENGTH(c.definition) <> DATALENGTH(definition.Definition)
            OR c.is_disabled = 1 OR c.is_not_trusted = 1 OR c.is_not_for_replication = 1
        ORDER BY t.TableName, e.ConstraintName;
        IF @Message IS NOT NULL
            THROW 51416, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'dbo.', t.TableName, N' có thêm index, FK, CHECK, trigger hoặc loại bảng ngoài thiết kế.')
        FROM @Tables AS t
        JOIN sys.tables AS actual ON actual.object_id = t.ObjectId
        WHERE (SELECT COUNT(*) FROM sys.indexes WHERE object_id = t.ObjectId AND index_id > 0)
                <> (SELECT COUNT(*) FROM @Indexes AS e WHERE e.TableName = t.TableName)
            OR (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id = t.ObjectId)
                <> (SELECT COUNT(*) FROM @ForeignKeys AS e WHERE e.TableName = t.TableName)
            OR (SELECT COUNT(*) FROM sys.foreign_keys WHERE referenced_object_id = t.ObjectId)
                <> (SELECT COUNT(*) FROM @ForeignKeys AS e
                    JOIN @Tables AS source ON source.TableName = e.TableName AND source.ObjectId IS NOT NULL
                    WHERE e.TargetTable = t.TableName)
            OR (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id = t.ObjectId)
                <> (SELECT COUNT(*) FROM @ExpectedChecks AS e WHERE e.TableName = t.TableName)
            OR EXISTS (SELECT 1 FROM sys.triggers WHERE parent_id = t.ObjectId)
            OR actual.temporal_type <> 0 OR actual.is_memory_optimized = 1 OR actual.is_filetable = 1
            OR actual.is_node = 1 OR actual.is_edge = 1
        ORDER BY t.TableName;
        IF @Message IS NOT NULL
            THROW 51417, @Message, 1;

        IF @ShiftChangeRequestId IS NOT NULL
            BREAK;
        IF @Applied = 1
            THROW 51418, N'Không tìm thấy schema ShiftChangeRequests sau khi triển khai. Transaction sẽ rollback.', 1;

        SELECT TOP (1) @Message = CONCAT(N'Tên đối tượng dbo.', o.name, N' đã được dùng. Cần audit trước khi triển khai.')
        FROM sys.objects AS o
        WHERE o.schema_id = SCHEMA_ID(N'dbo') AND (
            o.name = N'PK_ShiftChangeRequests'
            OR EXISTS (SELECT 1 FROM @ForeignKeys AS f WHERE f.TableName = N'ShiftChangeRequests' AND f.ForeignKeyName = o.name)
            OR EXISTS (SELECT 1 FROM @ExpectedChecks AS e WHERE e.TableName = N'ShiftChangeRequests' AND e.ConstraintName = o.name)
        )
        ORDER BY o.name;
        IF @Message IS NOT NULL
            THROW 51419, @Message, 1;

        -- SQL do EF Core sinh cho AddLeaveRequests -> AddShiftChangeRequests.
        -- Chỉ định dbo cho hai bảng tham chiếu và lịch sử. DDL dùng chung transaction với bước xác minh.
        EXEC sys.sp_executesql N'
            CREATE TABLE [dbo].[ShiftChangeRequests] (
                [Id] uniqueidentifier NOT NULL,
                [UserId] uniqueidentifier NOT NULL,
                [OriginalShiftAssignmentId] uniqueidentifier NOT NULL,
                [ShiftAssignmentId] uniqueidentifier NULL,
                [WorkDate] date NOT NULL,
                [ShiftName] nvarchar(100) NOT NULL,
                [ScheduledStartUtc] datetime2(7) NOT NULL,
                [ScheduledEndUtc] datetime2(7) NOT NULL,
                [Reason] nvarchar(1000) NOT NULL,
                [Status] nvarchar(16) NOT NULL DEFAULT N''Pending'',
                [CreatedAt] datetime2 NOT NULL,
                [UpdatedAt] datetime2 NULL,
                [CreatedBy] nvarchar(36) NULL,
                [UpdatedBy] nvarchar(36) NULL,
                CONSTRAINT [PK_ShiftChangeRequests] PRIMARY KEY ([Id]),
                CONSTRAINT [CK_ShiftChangeRequests_ScheduledTime] CHECK ([ScheduledEndUtc] > [ScheduledStartUtc]),
                CONSTRAINT [CK_ShiftChangeRequests_ShiftAssignment] CHECK ([ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId]),
                CONSTRAINT [CK_ShiftChangeRequests_Status] CHECK (([Status] COLLATE Latin1_General_100_BIN2 = N''Pending'' AND DATALENGTH([Status]) = 14) OR ([Status] COLLATE Latin1_General_100_BIN2 IN (N''Approved'', N''Rejected'') AND DATALENGTH([Status]) = 16)),
                CONSTRAINT [FK_ShiftChangeRequests_ShiftAssignments_ShiftAssignmentId] FOREIGN KEY ([ShiftAssignmentId]) REFERENCES [dbo].[ShiftAssignments] ([Id]) ON DELETE SET NULL,
                CONSTRAINT [FK_ShiftChangeRequests_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id])
            );

            CREATE UNIQUE INDEX [IX_ShiftChangeRequests_OriginalShiftAssignmentId_Active] ON [dbo].[ShiftChangeRequests] ([OriginalShiftAssignmentId]) WHERE [Status] IN (N''Pending'', N''Approved'');

            CREATE INDEX [IX_ShiftChangeRequests_ShiftAssignmentId] ON [dbo].[ShiftChangeRequests] ([ShiftAssignmentId]);

            CREATE INDEX [IX_ShiftChangeRequests_UserId_CreatedAt_Id] ON [dbo].[ShiftChangeRequests] ([UserId], [CreatedAt] DESC, [Id] DESC);

            INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
            VALUES (N''20261202090215_AddShiftChangeRequests'', N''9.0.2'');';
        SET @Applied = 1;
    END;

    COMMIT TRANSACTION;

    SELECT @ActualInstance AS InstanceName, DB_NAME() AS DatabaseName,
        @MigrationId AS MigrationId, @ProductVersion AS ProductVersion,
        CASE WHEN @Applied = 1 THEN N'Đã triển khai và xác minh AddShiftChangeRequests.'
             ELSE N'AddShiftChangeRequests đã đồng bộ. Đã xác minh schema và migration history.' END AS Result;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
