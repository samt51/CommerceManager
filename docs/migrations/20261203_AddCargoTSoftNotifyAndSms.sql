BEGIN TRANSACTION;
ALTER TABLE [CargoShipments] ADD [TSoftNotifiedAt] datetimeoffset NULL;

ALTER TABLE [CargoShipments] ADD [TSoftNotifyAttempts] int NOT NULL DEFAULT 0;

ALTER TABLE [CargoShipments] ADD [TSoftNotifyMessage] nvarchar(500) NULL;

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261202222043_AddCargoTSoftNotify', N'9.0.9');

ALTER TABLE [CargoShipments] ADD [SmsAttempts] int NOT NULL DEFAULT 0;

ALTER TABLE [CargoShipments] ADD [SmsResult] nvarchar(500) NULL;

ALTER TABLE [CargoShipments] ADD [SmsSentAt] datetimeoffset NULL;

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261202222927_AddCargoSms', N'9.0.9');

COMMIT;
GO

