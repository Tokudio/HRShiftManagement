-- Đích do người triển khai xác nhận trong cửa sổ query trước khi chạy toàn bộ file.
-- Áp dụng trên baseline #11 (20261215012725_AddEmployeeAchievements) đã đồng bộ.
-- Xem quy trình backup trong database/updateSQL.txt.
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
    THROW 51800, N'Hãy điền @ExpectedInstance và @ExpectedDatabase đã xác minh trước khi chạy AddEmployeeAdminMessaging.', 1;

IF @ActualInstance IS NULL OR DB_ID() <= 4
    OR @ActualInstance COLLATE Latin1_General_100_CI_AS <> @ExpectedInstance COLLATE Latin1_General_100_CI_AS
    OR DATALENGTH(@ActualInstance) <> DATALENGTH(@ExpectedInstance)
    OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
    OR DATALENGTH(DB_NAME()) <> DATALENGTH(@ExpectedDatabase)
    OR DATABASEPROPERTYEX(DB_NAME(), N'Updateability') <> N'READ_WRITE'
BEGIN
    SET @Message = CONCAT(N'Đích không khớp hoặc không thể ghi. Kết nối hiện tại: ', @ActualInstance, N' / ', DB_NAME(), N'.');
    THROW 51801, @Message, 1;
END;

IF COALESCE(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'), 0) <> 1
    THROW 51802, N'Cần quyền VIEW DEFINITION trên database đích để đối chiếu đầy đủ metadata.', 1;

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
        @Resource = N'HRShiftManagement:AddNotifications',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;
    IF COALESCE(@LockResult, -999) NOT IN (0, 1)
        THROW 51803, N'Không lấy được khóa triển khai database. Hãy kiểm tra phiên chạy SQL khác.', 1;

    DECLARE @Migration nvarchar(150) = N'20261221022409_AddEmployeeAdminMessaging';
    DECLARE @Prereq nvarchar(150) = N'20261215012725_AddEmployeeAchievements';
    DECLARE @ProductVersion nvarchar(32) = N'9.0.2';

    IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL OR OBJECT_ID(N'dbo.Users', N'U') IS NULL
        THROW 51804, N'Thiếu bảng nền dbo.__EFMigrationsHistory hoặc dbo.Users.', 1;

    DECLARE @HasHistory bit = CASE WHEN EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @Migration AND ProductVersion = @ProductVersion
    ) THEN 1 ELSE 0 END;
    DECLARE @HasConversations bit = CASE WHEN OBJECT_ID(N'dbo.Conversations', N'U') IS NOT NULL THEN 1 ELSE 0 END;
    DECLARE @HasMessages bit = CASE WHEN OBJECT_ID(N'dbo.Messages', N'U') IS NOT NULL THEN 1 ELSE 0 END;

    IF NOT ((@HasHistory = 0 AND @HasConversations = 0 AND @HasMessages = 0)
         OR (@HasHistory = 1 AND @HasConversations = 1 AND @HasMessages = 1))
        THROW 51805, N'Trạng thái Conversations/Messages và __EFMigrationsHistory không đồng bộ. Dừng để audit.', 1;

    DECLARE @AlreadyApplied bit = @HasHistory;

    IF @AlreadyApplied = 0
    BEGIN
        IF NOT EXISTS (
            SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @Prereq AND ProductVersion = @ProductVersion
        )
            THROW 51806, N'Thiếu migration nền #11 (20261215012725_AddEmployeeAchievements). Hãy đồng bộ baseline trước.', 1;

        CREATE TABLE [dbo].[Conversations] (
            [Id] uniqueidentifier NOT NULL,
            [EmployeeId] uniqueidentifier NOT NULL,
            [LastMessageAtUtc] datetime2(7) NULL,
            [CreatedAt] datetime2(7) NOT NULL,
            [UpdatedAt] datetime2(7) NULL,
            [CreatedBy] nvarchar(36) NULL,
            [UpdatedBy] nvarchar(36) NULL,
            CONSTRAINT [PK_Conversations] PRIMARY KEY ([Id]),
            CONSTRAINT [FK_Conversations_Users_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Users] ([Id])
        );

        CREATE TABLE [dbo].[Messages] (
            [Id] uniqueidentifier NOT NULL,
            [ConversationId] uniqueidentifier NOT NULL,
            [SenderId] uniqueidentifier NOT NULL,
            [Content] nvarchar(max) NOT NULL,
            [SentAtUtc] datetime2(7) NOT NULL,
            [CreatedAt] datetime2(7) NOT NULL,
            [UpdatedAt] datetime2(7) NULL,
            [CreatedBy] nvarchar(36) NULL,
            [UpdatedBy] nvarchar(36) NULL,
            CONSTRAINT [PK_Messages] PRIMARY KEY ([Id]),
            CONSTRAINT [CK_Messages_Content_Length] CHECK (LEN([Content]) <= 5000),
            CONSTRAINT [CK_Messages_Content_NotEmpty] CHECK (LEN(LTRIM(RTRIM([Content]))) > 0),
            CONSTRAINT [FK_Messages_Conversations_ConversationId] FOREIGN KEY ([ConversationId]) REFERENCES [dbo].[Conversations] ([Id]),
            CONSTRAINT [FK_Messages_Users_SenderId] FOREIGN KEY ([SenderId]) REFERENCES [dbo].[Users] ([Id])
        );

        CREATE UNIQUE INDEX [IX_Conversations_EmployeeId]
            ON [dbo].[Conversations] ([EmployeeId]);

        CREATE INDEX [IX_Conversations_LastMessageAtUtc_Id]
            ON [dbo].[Conversations] ([LastMessageAtUtc] DESC, [Id] DESC);

        CREATE INDEX [IX_Messages_ConversationId_SentAtUtc_Id]
            ON [dbo].[Messages] ([ConversationId], [SentAtUtc], [Id]);

        CREATE INDEX [IX_Messages_SenderId]
            ON [dbo].[Messages] ([SenderId]);
    END;

    -- Hậu kiểm schema, index, FK và CHECK
    IF (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Conversations', N'U')) <> 7
        OR (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Messages', N'U')) <> 9
        THROW 51807, N'Số lượng cột của Conversations hoặc Messages không khớp thiết kế.', 1;

    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.Conversations', N'U')
          AND name = N'IX_Conversations_EmployeeId' AND is_unique = 1 AND is_disabled = 0
    ) OR NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.Messages', N'U')
          AND name = N'IX_Messages_ConversationId_SentAtUtc_Id' AND is_disabled = 0
    )
        THROW 51808, N'Index của Conversations hoặc Messages bị thiếu hoặc bị vô hiệu hóa.', 1;

    IF (SELECT COUNT(*) FROM sys.foreign_keys
        WHERE is_disabled = 0 AND is_not_trusted = 0 AND delete_referential_action = 0 AND (
            (parent_object_id = OBJECT_ID(N'dbo.Conversations', N'U') AND name = N'FK_Conversations_Users_EmployeeId')
            OR (parent_object_id = OBJECT_ID(N'dbo.Messages', N'U') AND name IN (N'FK_Messages_Conversations_ConversationId', N'FK_Messages_Users_SenderId'))
        )) <> 3
        OR (SELECT COUNT(*) FROM sys.check_constraints
            WHERE parent_object_id = OBJECT_ID(N'dbo.Messages', N'U')
              AND is_disabled = 0 AND is_not_trusted = 0
              AND name IN (N'CK_Messages_Content_Length', N'CK_Messages_Content_NotEmpty')) <> 2
        THROW 51809, N'FK hoặc CHECK của Conversations/Messages không khớp thiết kế.', 1;

    IF @AlreadyApplied = 0
        INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
        VALUES (@Migration, @ProductVersion);

    COMMIT TRANSACTION;
    SELECT @Migration AS MigrationId, @AlreadyApplied AS AlreadyApplied, DB_NAME() AS DatabaseName;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO

