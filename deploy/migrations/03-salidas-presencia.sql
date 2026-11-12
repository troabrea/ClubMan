BEGIN TRANSACTION;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103160000_SalidasYPresencia')
BEGIN
    ALTER TABLE [RegistroAcceso] ADD [Movimiento] int NOT NULL DEFAULT 0;
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103160000_SalidasYPresencia')
BEGIN
    ALTER TABLE [RegistroAcceso] ADD [EntradaId] uniqueidentifier NULL;
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103160000_SalidasYPresencia')
BEGIN
    ALTER TABLE [RegistroAcceso] ADD [Motivo] nvarchar(500) NULL;
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103160000_SalidasYPresencia')
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_RegistroAcceso_EntradaId] ON [RegistroAcceso] ([EntradaId]) WHERE [EntradaId] IS NOT NULL AND [Movimiento] = 1');
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103160000_SalidasYPresencia')
BEGIN
    ALTER TABLE [RegistroAcceso] ADD CONSTRAINT [FK_RegistroAcceso_RegistroAcceso_EntradaId] FOREIGN KEY ([EntradaId]) REFERENCES [RegistroAcceso] ([Id]) ON DELETE NO ACTION;
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103160000_SalidasYPresencia')
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261103160000_SalidasYPresencia', N'6.0.12');
END;
GO

COMMIT;
GO

