BEGIN TRANSACTION;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103132313_NotificacionesEventoPersistidas')
BEGIN
    CREATE TABLE [NotificacionEvento] (
        [Id] uniqueidentifier NOT NULL,
        [EventoId] bigint NOT NULL,
        [SocioId] bigint NOT NULL,
        [ReferenciaSolicitud] uniqueidentifier NOT NULL,
        [HuellaSolicitud] nvarchar(64) NOT NULL,
        [Destino] int NOT NULL,
        [Destinatario] nvarchar(320) NULL,
        [Asunto] nvarchar(512) NOT NULL,
        [Cuerpo] nvarchar(max) NOT NULL,
        [Estado] int NOT NULL,
        [CreadaUtc] datetime2 NOT NULL,
        [ProximoIntentoUtc] datetime2 NOT NULL,
        [ReservaHastaUtc] datetime2 NULL,
        [EnviadaUtc] datetime2 NULL,
        [Intentos] int NOT NULL,
        [Version] int NOT NULL,
        [UltimoError] nvarchar(256) NULL,
        CONSTRAINT [PK_NotificacionEvento] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103132313_NotificacionesEventoPersistidas')
BEGIN
    CREATE UNIQUE INDEX [IX_NotificacionEvento_SocioId_ReferenciaSolicitud_Destino] ON [NotificacionEvento] ([SocioId], [ReferenciaSolicitud], [Destino]);
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103132313_NotificacionesEventoPersistidas')
BEGIN
    CREATE INDEX [IX_NotificacionEvento_Estado_ProximoIntentoUtc] ON [NotificacionEvento] ([Estado], [ProximoIntentoUtc]);
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103132313_NotificacionesEventoPersistidas')
BEGIN
    CREATE INDEX [IX_NotificacionEvento_EventoId] ON [NotificacionEvento] ([EventoId]);
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103132313_NotificacionesEventoPersistidas')
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261103132313_NotificacionesEventoPersistidas', N'6.0.12');
END;
GO

COMMIT;
GO

