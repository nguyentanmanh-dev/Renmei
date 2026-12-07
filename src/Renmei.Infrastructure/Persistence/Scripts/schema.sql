-- =============================================================================
-- RENMEI DATABASE SCHEMA (SQL Server 2022+)
-- Đồng bộ với EF Core Migrations & CR-003..CR-007 (Single Source of Truth)
-- =============================================================================

IF NOT EXISTS (SELECT * FROM sys.databases WHERE name = 'RenmeiDb')
BEGIN
    CREATE DATABASE [RenmeiDb];
END
GO
USE [RenmeiDb];
GO

-- XÓA BẢNG THEO THỨ TỰ PHỤ THUỘC KHÓA NGOẠI (CON TRƯỚC, CHA SAU)
DROP TABLE IF EXISTS [DailyMetrics];
DROP TABLE IF EXISTS [Feedbacks];
DROP TABLE IF EXISTS [ChatMessages];
DROP TABLE IF EXISTS [ChatSessions];
DROP TABLE IF EXISTS [ChatScenarios];
DROP TABLE IF EXISTS [PlacementAttemptAnswers];
DROP TABLE IF EXISTS [PlacementAttempts];
DROP TABLE IF EXISTS [PlacementOptions];
DROP TABLE IF EXISTS [PlacementQuestions];
DROP TABLE IF EXISTS [DailyQueues];
DROP TABLE IF EXISTS [ReviewLogs];
DROP TABLE IF EXISTS [UserKanjiProgress];
DROP TABLE IF EXISTS [KanjiRevisions];
DROP TABLE IF EXISTS [ExampleWords];
DROP TABLE IF EXISTS [KanjiMeanings];
DROP TABLE IF EXISTS [KanjiReadings];
DROP TABLE IF EXISTS [Kanji];
DROP TABLE IF EXISTS [ImportBatches];
DROP TABLE IF EXISTS [ContentSources];
DROP TABLE IF EXISTS [AuditLogs];
DROP TABLE IF EXISTS [UserStreaks];
DROP TABLE IF EXISTS [UserTokens];
DROP TABLE IF EXISTS [RefreshTokens];
DROP TABLE IF EXISTS [UserRoles];
DROP TABLE IF EXISTS [Roles];
DROP TABLE IF EXISTS [Users];
GO

-- =============================================================================
-- PHẦN 1: CÁC BẢNG R1 ĐÃ HIỆN THỰC TRONG EF CORE (Renmei.Domain / Migrations)
-- =============================================================================

CREATE TABLE [Users] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY,
    [Email] nvarchar(256) NOT NULL,
    [PasswordHash] nvarchar(512) NOT NULL,
    [DisplayName] nvarchar(100) NULL,
    [CurrentLevel] int NULL,
    [DailyNewCardGoal] int NOT NULL DEFAULT 10,
    [TimeZone] nvarchar(64) NOT NULL DEFAULT 'UTC',
    [PreferredStudyTime] varchar(5) NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT 'Active',
    [EmailConfirmed] bit NOT NULL DEFAULT 0,
    [CreatedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    [LastLoginAt] datetime2 NULL,
    [DeletedAt] datetime2 NULL,
    CONSTRAINT [CK_Users_CurrentLevel] CHECK ([CurrentLevel] IS NULL OR [CurrentLevel] BETWEEN 1 AND 5),
    CONSTRAINT [CK_Users_DailyNewCardGoal] CHECK ([DailyNewCardGoal] BETWEEN 1 AND 100)
);
GO

CREATE UNIQUE INDEX [IX_Users_Email]
ON [Users]([Email])
WHERE [DeletedAt] IS NULL;
GO

CREATE TABLE [Roles] (
    [Id] int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    [Name] nvarchar(30) NOT NULL
);
GO

CREATE UNIQUE INDEX [IX_Roles_Name] ON [Roles]([Name]);
GO

SET IDENTITY_INSERT [Roles] ON;
INSERT INTO [Roles] ([Id], [Name]) VALUES (1, N'User'), (2, N'Editor'), (3, N'Admin');
SET IDENTITY_INSERT [Roles] OFF;
GO

CREATE TABLE [UserRoles] (
    [UserId] uniqueidentifier NOT NULL,
    [RoleId] int NOT NULL,
    CONSTRAINT [PK_UserRoles] PRIMARY KEY ([UserId], [RoleId]),
    CONSTRAINT [FK_UserRoles_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users]([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_UserRoles_Roles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [Roles]([Id]) ON DELETE NO ACTION
);
GO

CREATE INDEX [IX_UserRoles_RoleId] ON [UserRoles]([RoleId]);
GO

CREATE TABLE [RefreshTokens] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY,
    [UserId] uniqueidentifier NOT NULL,
    [TokenHash] nvarchar(128) NOT NULL,
    [TokenFamilyId] uniqueidentifier NOT NULL,
    [ReplacedByTokenHash] nvarchar(128) NULL,
    [ExpiresAt] datetime2 NOT NULL,
    [RevokedAt] datetime2 NULL,
    [RevokedReason] nvarchar(100) NULL,
    [CreatedByIp] nvarchar(50) NULL,
    [RevokedByIp] nvarchar(50) NULL,
    [DeviceInfo] nvarchar(255) NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT [FK_RefreshTokens_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users]([Id]) ON DELETE CASCADE
);
GO

CREATE UNIQUE INDEX [IX_RefreshTokens_TokenHash] ON [RefreshTokens]([TokenHash]);
CREATE INDEX [IX_RefreshTokens_TokenFamilyId] ON [RefreshTokens]([TokenFamilyId]);
CREATE INDEX [IX_RefreshTokens_UserId] ON [RefreshTokens]([UserId]);
GO

CREATE TABLE [UserTokens] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY,
    [UserId] uniqueidentifier NOT NULL,
    [Purpose] nvarchar(20) NOT NULL,
    [TokenHash] nvarchar(128) NOT NULL,
    [ExpiresAt] datetime2 NOT NULL,
    [UsedAt] datetime2 NULL,
    CONSTRAINT [FK_UserTokens_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users]([Id]) ON DELETE CASCADE
);
GO

CREATE UNIQUE INDEX [IX_UserTokens_TokenHash] ON [UserTokens]([TokenHash]);
CREATE INDEX [IX_UserTokens_UserId] ON [UserTokens]([UserId]);
GO

CREATE TABLE [UserStreaks] (
    [UserId] uniqueidentifier NOT NULL PRIMARY KEY,
    [CurrentStreak] int NOT NULL DEFAULT 0,
    [LongestStreak] int NOT NULL DEFAULT 0,
    [LastStudyDate] date NULL,
    [StreakFreezeCount] int NOT NULL DEFAULT 0,
    [LastFreezeGrantMonth] date NULL,
    CONSTRAINT [FK_UserStreaks_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users]([Id]) ON DELETE CASCADE,
    CONSTRAINT [CK_UserStreaks_Current] CHECK ([CurrentStreak] >= 0),
    CONSTRAINT [CK_UserStreaks_Longest] CHECK ([LongestStreak] >= [CurrentStreak]),
    CONSTRAINT [CK_UserStreaks_Freeze] CHECK ([StreakFreezeCount] >= 0)
);
GO

CREATE TABLE [ContentSources] (
    [Id] int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    [Name] nvarchar(200) NOT NULL,
    [Usage] nvarchar(200) NOT NULL DEFAULT 'general',
    [License] nvarchar(100) NOT NULL,
    [LicenseUrl] nvarchar(500) NULL,
    [AttributionText] nvarchar(max) NULL,
    [Url] nvarchar(500) NULL,
    [LicenseCheckedAt] datetime2 NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
);
GO

CREATE UNIQUE INDEX [IX_ContentSources_Name] ON [ContentSources]([Name]);
GO

CREATE TABLE [ImportBatches] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY,
    [SourceId] int NOT NULL,
    [RunBy] uniqueidentifier NULL,
    [Status] nvarchar(20) NOT NULL,
    [TotalRows] int NOT NULL,
    [InsertedCount] int NOT NULL,
    [UpdatedCount] int NOT NULL,
    [SkippedCount] int NOT NULL,
    [ErrorCount] int NOT NULL,
    [ReportJson] nvarchar(max) NULL,
    [StartedAt] datetime2 NOT NULL,
    [FinishedAt] datetime2 NULL,
    CONSTRAINT [FK_ImportBatches_ContentSources_SourceId] FOREIGN KEY ([SourceId]) REFERENCES [ContentSources]([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_ImportBatches_Users_RunBy] FOREIGN KEY ([RunBy]) REFERENCES [Users]([Id]) ON DELETE NO ACTION
);
GO

CREATE TABLE [Kanji] (
    [Id] int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    [Character] nvarchar(4) COLLATE Latin1_General_100_BIN2 NOT NULL,
    [JlptLevel] int NOT NULL,
    [StrokeCount] int NULL,
    [Radical] nvarchar(4) NULL,
    [MnemonicVi] nvarchar(500) NULL,
    [MnemonicImageUrl] nvarchar(500) NULL,
    [StrokeOrderAnimationUrl] nvarchar(500) NULL,
    [AudioUrl] nvarchar(500) NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT 'Draft',
    [Version] int NOT NULL DEFAULT 1,
    [SourceId] int NOT NULL,
    [SourceRef] nvarchar(100) NULL,
    [ImportBatchId] uniqueidentifier NULL,
    [CreatedBy] uniqueidentifier NULL,
    [UpdatedBy] uniqueidentifier NULL,
    [ReviewedBy] uniqueidentifier NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    [UpdatedAt] datetime2 NULL,
    [ReviewedAt] datetime2 NULL,
    [PublishedAt] datetime2 NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_Kanji_JlptLevel] CHECK ([JlptLevel] BETWEEN 1 AND 5),
    CONSTRAINT [CK_Kanji_Status] CHECK ([Status] IN ('Draft', 'InReview', 'Published', 'Archived')),
    CONSTRAINT [CK_Kanji_Version] CHECK ([Version] >= 1),
    CONSTRAINT [FK_Kanji_ContentSources_SourceId] FOREIGN KEY ([SourceId]) REFERENCES [ContentSources]([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_Kanji_ImportBatches_ImportBatchId] FOREIGN KEY ([ImportBatchId]) REFERENCES [ImportBatches]([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_Kanji_Users_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [Users]([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_Kanji_Users_UpdatedBy] FOREIGN KEY ([UpdatedBy]) REFERENCES [Users]([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_Kanji_Users_ReviewedBy] FOREIGN KEY ([ReviewedBy]) REFERENCES [Users]([Id]) ON DELETE NO ACTION
);
GO

CREATE UNIQUE INDEX [IX_Kanji_Character] ON [Kanji]([Character]);
CREATE INDEX [IX_Kanji_JlptLevel_Status] ON [Kanji]([JlptLevel], [Status]);
GO

CREATE TABLE [KanjiReadings] (
    [Id] int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    [KanjiId] int NOT NULL,
    [Type] nvarchar(20) NOT NULL,
    [Reading] nvarchar(50) NOT NULL,
    [Romaji] nvarchar(50) NULL,
    [IsPrimary] bit NOT NULL,
    [SortOrder] int NOT NULL,
    CONSTRAINT [FK_KanjiReadings_Kanji_KanjiId] FOREIGN KEY ([KanjiId]) REFERENCES [Kanji]([Id]) ON DELETE CASCADE
);
GO

CREATE INDEX [IX_KanjiReadings_KanjiId_Type] ON [KanjiReadings]([KanjiId], [Type]);
GO

CREATE TABLE [KanjiMeanings] (
    [Id] int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    [KanjiId] int NOT NULL,
    [Language] nvarchar(10) NOT NULL DEFAULT 'vi',
    [Type] nvarchar(20) NOT NULL,
    [Text] nvarchar(300) NOT NULL,
    [IsPrimary] bit NOT NULL,
    [SortOrder] int NOT NULL,
    CONSTRAINT [FK_KanjiMeanings_Kanji_KanjiId] FOREIGN KEY ([KanjiId]) REFERENCES [Kanji]([Id]) ON DELETE CASCADE
);
GO

CREATE INDEX [IX_KanjiMeanings_KanjiId_Type] ON [KanjiMeanings]([KanjiId], [Type]);
GO

CREATE TABLE [ExampleWords] (
    [Id] int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    [KanjiId] int NOT NULL,
    [Word] nvarchar(100) NOT NULL,
    [Reading] nvarchar(100) NOT NULL,
    [MeaningVi] nvarchar(300) NOT NULL,
    [SentenceJa] nvarchar(500) NULL,
    [JlptLevel] int NULL,
    [SourceId] int NOT NULL,
    [SourceRef] nvarchar(100) NULL,
    [SortOrder] int NOT NULL,
    CONSTRAINT [CK_ExampleWords_JlptLevel] CHECK ([JlptLevel] IS NULL OR [JlptLevel] BETWEEN 1 AND 5),
    CONSTRAINT [FK_ExampleWords_Kanji_KanjiId] FOREIGN KEY ([KanjiId]) REFERENCES [Kanji]([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_ExampleWords_ContentSources_SourceId] FOREIGN KEY ([SourceId]) REFERENCES [ContentSources]([Id]) ON DELETE NO ACTION
);
GO

CREATE INDEX [IX_ExampleWords_KanjiId] ON [ExampleWords]([KanjiId]);
GO

CREATE TABLE [KanjiRevisions] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY,
    [KanjiId] int NOT NULL,
    [Version] int NOT NULL,
    [ContentJson] nvarchar(max) NOT NULL,
    [CreatedBy] uniqueidentifier NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT [CK_KanjiRevisions_Version] CHECK ([Version] >= 1),
    CONSTRAINT [FK_KanjiRevisions_Kanji_KanjiId] FOREIGN KEY ([KanjiId]) REFERENCES [Kanji]([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_KanjiRevisions_Users_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [Users]([Id]) ON DELETE NO ACTION
);
GO

CREATE UNIQUE INDEX [IX_KanjiRevisions_KanjiId_Version] ON [KanjiRevisions]([KanjiId], [Version]);
GO

CREATE TABLE [UserKanjiProgress] (
    [UserId] uniqueidentifier NOT NULL,
    [KanjiId] int NOT NULL,
    [EaseFactor] float NOT NULL DEFAULT 2.5,
    [IntervalDays] int NOT NULL DEFAULT 0,
    [Repetitions] int NOT NULL DEFAULT 0,
    [LapseCount] int NOT NULL DEFAULT 0,
    [DueDate] date NULL,
    [LastReviewedAt] datetime2 NULL,
    [State] nvarchar(20) NOT NULL DEFAULT 'New',
    [IsLeech] bit NOT NULL DEFAULT 0,
    CONSTRAINT [PK_UserKanjiProgress] PRIMARY KEY ([UserId], [KanjiId]),
    CONSTRAINT [CK_UserKanjiProgress_EaseFactor] CHECK ([EaseFactor] >= 1.3),
    CONSTRAINT [CK_UserKanjiProgress_IntervalDays] CHECK ([IntervalDays] >= 0),
    CONSTRAINT [CK_UserKanjiProgress_Repetitions] CHECK ([Repetitions] >= 0),
    CONSTRAINT [CK_UserKanjiProgress_LapseCount] CHECK ([LapseCount] >= 0),
    CONSTRAINT [CK_UserKanjiProgress_State] CHECK ([State] IN ('New', 'Learning', 'Review', 'Mastered')),
    CONSTRAINT [FK_UserKanjiProgress_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users]([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_UserKanjiProgress_Kanji_KanjiId] FOREIGN KEY ([KanjiId]) REFERENCES [Kanji]([Id]) ON DELETE NO ACTION
);
GO

CREATE INDEX [IX_UserKanjiProgress_UserId_DueDate] ON [UserKanjiProgress]([UserId], [DueDate]);
CREATE INDEX [IX_UserKanjiProgress_UserId_State] ON [UserKanjiProgress]([UserId], [State]);
GO

CREATE TABLE [ReviewLogs] (
    [Id] bigint IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    [UserId] uniqueidentifier NOT NULL,
    [KanjiId] int NOT NULL,
    [ClientEventId] uniqueidentifier NOT NULL,
    [Rating] int NOT NULL,
    [PrevEase] float NOT NULL,
    [NewEase] float NOT NULL,
    [PrevInterval] int NOT NULL,
    [NewInterval] int NOT NULL,
    [TimeTakenMs] int NULL,
    [ReviewedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT [CK_ReviewLogs_ClientEventId] CHECK ([ClientEventId] <> '00000000-0000-0000-0000-000000000000'),
    CONSTRAINT [CK_ReviewLogs_Rating] CHECK ([Rating] BETWEEN 0 AND 5),
    CONSTRAINT [CK_ReviewLogs_EaseFactor] CHECK ([PrevEase] >= 1.3 AND [NewEase] >= 1.3),
    CONSTRAINT [CK_ReviewLogs_Interval] CHECK ([PrevInterval] >= 0 AND [NewInterval] >= 0),
    CONSTRAINT [CK_ReviewLogs_TimeTakenMs] CHECK ([TimeTakenMs] IS NULL OR [TimeTakenMs] >= 0),
    CONSTRAINT [FK_ReviewLogs_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users]([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_ReviewLogs_Kanji_KanjiId] FOREIGN KEY ([KanjiId]) REFERENCES [Kanji]([Id]) ON DELETE NO ACTION
);
GO

CREATE UNIQUE INDEX [IX_ReviewLogs_ClientEventId] ON [ReviewLogs]([ClientEventId]);
CREATE INDEX [IX_ReviewLogs_UserId_ReviewedAt] ON [ReviewLogs]([UserId], [ReviewedAt]);
GO

CREATE TABLE [AuditLogs] (
    [Id] bigint IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    [ActorUserId] uniqueidentifier NULL,
    [Action] nvarchar(100) NOT NULL,
    [EntityType] nvarchar(100) NOT NULL,
    [EntityId] nvarchar(64) NOT NULL,
    [DetailsJson] nvarchar(max) NULL,
    [IpAddress] nvarchar(45) NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT [FK_AuditLogs_Users_ActorUserId] FOREIGN KEY ([ActorUserId]) REFERENCES [Users]([Id]) ON DELETE NO ACTION
);
GO

CREATE INDEX [IX_AuditLogs_CreatedAt] ON [AuditLogs]([CreatedAt]);
CREATE INDEX [IX_AuditLogs_EntityType_EntityId] ON [AuditLogs]([EntityType], [EntityId]);
GO

-- =============================================================================
-- PHẦN 2: CÁC BẢNG R1 DỰ KIẾN CÀI ĐẶT Ở CÁC TUẦN TIẾP THEO (FR-002, 004, 007, 012, 014, 015)
-- =============================================================================

CREATE TABLE [DailyQueues] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY DEFAULT NEWID(),
    [UserId] uniqueidentifier NOT NULL,
    [Date] date NOT NULL,
    [NewCardsCount] int NOT NULL DEFAULT 0,
    [ReviewCardsCount] int NOT NULL DEFAULT 0,
    [CompletedCount] int NOT NULL DEFAULT 0,
    CONSTRAINT [FK_DailyQueues_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users]([Id]) ON DELETE CASCADE
);
GO

CREATE UNIQUE INDEX [IX_DailyQueues_UserId_Date] ON [DailyQueues]([UserId], [Date]);
GO

CREATE TABLE [PlacementQuestions] (
    [Id] int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    [KanjiId] int NULL,
    [Content] nvarchar(max) NOT NULL,
    [JlptLevel] int NOT NULL CHECK ([JlptLevel] BETWEEN 1 AND 5),
    [IsActive] bit NOT NULL DEFAULT 1,
    CONSTRAINT [FK_PlacementQuestions_Kanji_KanjiId] FOREIGN KEY ([KanjiId]) REFERENCES [Kanji]([Id]) ON DELETE SET NULL
);
GO

CREATE TABLE [PlacementOptions] (
    [Id] int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    [QuestionId] int NOT NULL,
    [OptionText] nvarchar(max) NOT NULL,
    [IsCorrect] bit NOT NULL DEFAULT 0,
    CONSTRAINT [FK_PlacementOptions_PlacementQuestions_QuestionId] FOREIGN KEY ([QuestionId]) REFERENCES [PlacementQuestions]([Id]) ON DELETE CASCADE
);
GO

CREATE TABLE [PlacementAttempts] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY DEFAULT NEWID(),
    [UserId] uniqueidentifier NOT NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT 'InProgress',
    [TotalQuestions] int NOT NULL DEFAULT 0,
    [CorrectCount] int NOT NULL DEFAULT 0,
    [ScorePercentage] float NULL,
    [SuggestedLevel] int NULL,
    [StartedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    [CompletedAt] datetime2 NULL,
    CONSTRAINT [FK_PlacementAttempts_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users]([Id]) ON DELETE CASCADE,
    CONSTRAINT [CK_PlacementAttempts_Status] CHECK ([Status] IN ('InProgress', 'Completed', 'Abandoned')),
    CONSTRAINT [CK_PlacementAttempts_SuggestedLevel] CHECK ([SuggestedLevel] IS NULL OR [SuggestedLevel] BETWEEN 1 AND 5)
);
GO

CREATE TABLE [PlacementAttemptAnswers] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY DEFAULT NEWID(),
    [AttemptId] uniqueidentifier NOT NULL,
    [QuestionId] int NOT NULL,
    [SelectedOptionId] int NULL,
    [IsCorrect] bit NOT NULL DEFAULT 0,
    [AnsweredAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT [FK_PlacementAttemptAnswers_PlacementAttempts_AttemptId] FOREIGN KEY ([AttemptId]) REFERENCES [PlacementAttempts]([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_PlacementAttemptAnswers_PlacementQuestions_QuestionId] FOREIGN KEY ([QuestionId]) REFERENCES [PlacementQuestions]([Id]),
    CONSTRAINT [FK_PlacementAttemptAnswers_PlacementOptions_SelectedOptionId] FOREIGN KEY ([SelectedOptionId]) REFERENCES [PlacementOptions]([Id])
);
GO

CREATE TABLE [ChatScenarios] (
    [Id] int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    [Title] nvarchar(255) NOT NULL,
    [JlptLevel] int NOT NULL DEFAULT 5 CHECK ([JlptLevel] BETWEEN 1 AND 5),
    [RoleplayContext] nvarchar(max) NOT NULL,
    [SuggestedKanjiIdsJson] nvarchar(max) NULL,
    [IsActive] bit NOT NULL DEFAULT 1
);
GO

CREATE TABLE [ChatSessions] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY DEFAULT NEWID(),
    [UserId] uniqueidentifier NOT NULL,
    [ScenarioId] int NOT NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT 'Active',
    [TargetKanjiIdsJson] nvarchar(max) NULL,
    [UsedKanjiIdsJson] nvarchar(max) NULL,
    [FeedbackSummaryJson] nvarchar(max) NULL,
    [StartedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    [EndedAt] datetime2 NULL,
    CONSTRAINT [FK_ChatSessions_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users]([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_ChatSessions_ChatScenarios_ScenarioId] FOREIGN KEY ([ScenarioId]) REFERENCES [ChatScenarios]([Id]),
    CONSTRAINT [CK_ChatSessions_Status] CHECK ([Status] IN ('Active', 'Completed', 'Abandoned'))
);
GO

CREATE TABLE [ChatMessages] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY DEFAULT NEWID(),
    [SessionId] uniqueidentifier NOT NULL,
    [SenderRole] nvarchar(20) NOT NULL,
    [Content] nvarchar(max) NOT NULL,
    [FuriganaContent] nvarchar(max) NULL,
    [DetectedKanjiJson] nvarchar(max) NULL,
    [GrammarCorrectionJson] nvarchar(max) NULL,
    [TokenCount] int NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT [FK_ChatMessages_ChatSessions_SessionId] FOREIGN KEY ([SessionId]) REFERENCES [ChatSessions]([Id]) ON DELETE CASCADE,
    CONSTRAINT [CK_ChatMessages_SenderRole] CHECK ([SenderRole] IN ('User', 'Assistant', 'System'))
);
GO

CREATE TABLE [Feedbacks] (
    [Id] uniqueidentifier NOT NULL PRIMARY KEY DEFAULT NEWID(),
    [UserId] uniqueidentifier NOT NULL,
    [KanjiId] int NULL,
    [Type] nvarchar(50) NOT NULL,
    [Description] nvarchar(max) NOT NULL,
    [Status] nvarchar(50) NOT NULL DEFAULT 'Open',
    [AdminNote] nvarchar(max) NULL,
    [ResolvedBy] uniqueidentifier NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    [UpdatedAt] datetime2 NULL,
    CONSTRAINT [FK_Feedbacks_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users]([Id]),
    CONSTRAINT [FK_Feedbacks_Kanji_KanjiId] FOREIGN KEY ([KanjiId]) REFERENCES [Kanji]([Id]),
    CONSTRAINT [FK_Feedbacks_Users_ResolvedBy] FOREIGN KEY ([ResolvedBy]) REFERENCES [Users]([Id])
);
GO

CREATE TABLE [DailyMetrics] (
    [Date] date NOT NULL PRIMARY KEY,
    [Dau] int NOT NULL DEFAULT 0,
    [Wau] int NOT NULL DEFAULT 0,
    [Mau] int NOT NULL DEFAULT 0,
    [TotalReviews] int NOT NULL DEFAULT 0,
    [D1Retention] float NULL,
    [D7Retention] float NULL,
    [D30Retention] float NULL
);
GO
