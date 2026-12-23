-- Seed tùy chọn. Triển khai migration huy hiệu và chép ảnh theo database/updateSQL.txt trước khi chạy.
-- Điền instance và database đã xác minh. Script chỉ thêm huy hiệu chưa tồn tại theo tên.
DECLARE @ExpectedInstance sysname = NULL;
DECLARE @ExpectedDatabase sysname = NULL;
SET NOCOUNT ON;

IF @@TRANCOUNT <> 0
BEGIN
    RAISERROR(N'Mở cửa sổ query mới không có transaction.', 16, 1);
    RETURN;
END;

IF NULLIF(TRIM(@ExpectedInstance), N'') IS NULL OR NULLIF(TRIM(@ExpectedDatabase), N'') IS NULL
   OR DB_ID() <= 4
   OR ISNULL(CONVERT(sysname, SERVERPROPERTY(N'ServerName')), N'') COLLATE Latin1_General_100_CI_AS
      <> @ExpectedInstance COLLATE Latin1_General_100_CI_AS
   OR DATALENGTH(CONVERT(sysname, SERVERPROPERTY(N'ServerName'))) <> DATALENGTH(@ExpectedInstance)
   OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
   OR DATALENGTH(DB_NAME()) <> DATALENGTH(@ExpectedDatabase)
   OR DATABASEPROPERTYEX(DB_NAME(), N'Updateability') <> N'READ_WRITE'
    THROW 51780, N'Chọn đúng instance và database Development trước khi seed.', 1;

IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL OR OBJECT_ID(N'dbo.Badges', N'U') IS NULL
    THROW 51781, N'Thiếu bảng Badges hoặc migration history. Hãy cập nhật database trước.', 1;

IF NOT EXISTS (
    SELECT 1 FROM dbo.__EFMigrationsHistory
    WHERE MigrationId = N'20261215012725_AddEmployeeAchievements' AND ProductVersion = N'9.0.2'
)
    THROW 51782, N'Migration huy hiệu chưa được xác minh.', 1;

SET XACT_ABORT ON;
SET IMPLICIT_TRANSACTIONS OFF;

DECLARE @Samples TABLE (
    SortOrder int PRIMARY KEY,
    Name nvarchar(120) COLLATE DATABASE_DEFAULT NOT NULL UNIQUE,
    Description nvarchar(1000) NOT NULL,
    ImagePath varchar(80) NOT NULL,
    RewardPoints int NOT NULL
);

INSERT INTO @Samples (SortOrder, Name, Description, ImagePath, RewardPoints) VALUES
    (1, N'Nhân viên xuất sắc', N'Ghi nhận những đóng góp và thành tích nổi bật trong công việc.', '0607d2299cfb2207d9a662539758aa3d933b5dbbbbc53f0aaa72cb489571a8db.png', 200),
    (2, N'Bậc thầy đúng giờ', N'Ghi nhận tinh thần kỷ luật và ý thức tuân thủ giờ làm việc.', '09f5892b3bf38bc32fb688fa91856756644db46eaeb21adfc8c592d7b4f396e9.png', 100),
    (3, N'Tinh thần đồng đội', N'Tích cực hợp tác, hỗ trợ đồng nghiệp và đóng góp vào thành công chung của tập thể.', '31abfe12e64f846509a068e8ded29dcb2e1e3323228b24e0ad09f4b630a8eb28.png', 150),
    (4, N'Nỗ lực không ngừng', N'Luôn chủ động học hỏi, vượt qua khó khăn và cải thiện bản thân.', 'a36fa12acc3e3c3f21c2d770ae3c4793b1ed483f1283b53e44341963e28c029e.png', 100),
    (5, N'Ngôi sao sáng tạo', N'Đóng góp những ý tưởng sáng tạo giúp nâng cao hiệu quả công việc.', '8a22ee176f43e757d58f8c2d3d8253cd7eb3734c01cc6a44e27d2d2f2eb18f5c.png', 250);

DECLARE @Inserted TABLE (Name nvarchar(120) COLLATE DATABASE_DEFAULT PRIMARY KEY);
BEGIN TRY
    BEGIN TRANSACTION;

    -- Giữ khóa trong lúc kiểm tra tên và thêm dữ liệu để hai phiên seed không tạo bản trùng.
    INSERT INTO dbo.Badges (Id, Name, Description, ImagePath, RewardPoints, IsActive, CreatedAt, CreatedBy)
    OUTPUT inserted.Name INTO @Inserted (Name)
    SELECT NEWID(), s.Name, s.Description, s.ImagePath, s.RewardPoints, 1, SYSUTCDATETIME(), N'seed:sample-badges'
    FROM @Samples s
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Badges b WITH (UPDLOCK, HOLDLOCK) WHERE b.Name = s.Name);

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

SELECT s.Name, CASE WHEN i.Name IS NULL THEN N'Skipped' ELSE N'Inserted' END AS Result
FROM @Samples s LEFT JOIN @Inserted i ON i.Name = s.Name
ORDER BY s.SortOrder;
