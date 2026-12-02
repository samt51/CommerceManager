BEGIN TRANSACTION;
CREATE TABLE [CargoShipments] (
    [Id] uniqueidentifier NOT NULL,
    [Carrier] nvarchar(20) NOT NULL,
    [OrderCode] nvarchar(64) NOT NULL,
    [IntegrationCode] nvarchar(32) NOT NULL,
    [WaybillNumber] nvarchar(16) NOT NULL,
    [ReceiverName] nvarchar(100) NOT NULL,
    [ReceiverPhone] nvarchar(20) NOT NULL,
    [ReceiverAddress] nvarchar(250) NOT NULL,
    [ReceiverCity] nvarchar(40) NOT NULL,
    [ReceiverTown] nvarchar(40) NOT NULL,
    [Status] int NOT NULL,
    [ResultCode] nvarchar(20) NULL,
    [ResultMessage] nvarchar(500) NULL,
    [TrackingNumber] nvarchar(64) NULL,
    [LastStatus] nvarchar(200) NULL,
    [LastCheckedAt] datetimeoffset NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [CancelledAt] datetimeoffset NULL,
    CONSTRAINT [PK_CargoShipments] PRIMARY KEY ([Id])
);

CREATE TABLE [CargoShipmentPieces] (
    [Id] uniqueidentifier NOT NULL,
    [CargoShipmentId] uniqueidentifier NOT NULL,
    [Index] int NOT NULL,
    [Barcode] nvarchar(64) NOT NULL,
    [Weight] decimal(9,3) NOT NULL,
    [Desi] decimal(9,3) NOT NULL,
    CONSTRAINT [PK_CargoShipmentPieces] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_CargoShipmentPieces_CargoShipments_CargoShipmentId] FOREIGN KEY ([CargoShipmentId]) REFERENCES [CargoShipments] ([Id]) ON DELETE CASCADE
);

CREATE UNIQUE INDEX [IX_CargoShipmentPieces_Barcode] ON [CargoShipmentPieces] ([Barcode]);

CREATE INDEX [IX_CargoShipmentPieces_CargoShipmentId] ON [CargoShipmentPieces] ([CargoShipmentId]);

CREATE INDEX [IX_CargoShipments_IntegrationCode] ON [CargoShipments] ([IntegrationCode]);

CREATE INDEX [IX_CargoShipments_OrderCode] ON [CargoShipments] ([OrderCode]);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261202181302_AddCargoShipments', N'9.0.9');

ALTER TABLE [CargoShipments] ADD [CodAmount] decimal(18,2) NULL;

ALTER TABLE [CargoShipments] ADD [CodCollection] nvarchar(20) NULL;

ALTER TABLE [CargoShipments] ADD [IsAutomatic] bit NOT NULL DEFAULT CAST(0 AS bit);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261202184950_AddCargoCodAndAutomatic', N'9.0.9');

COMMIT;
GO

