BEGIN TRANSACTION;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103122806_RegistroIndividualAccesos')
BEGIN
    CREATE TABLE [RegistroAcceso] (
        [Id] uniqueidentifier NOT NULL,
        [FechaHoraUtc] datetime2 NOT NULL,
        [Periodo] nvarchar(7) NOT NULL,
        [SocioId] bigint NULL,
        [CarnetId] nvarchar(max) NULL,
        [TipoPersona] int NOT NULL,
        [ReferenciaPersonaId] bigint NULL,
        [NumeroIdentidad] nvarchar(max) NULL,
        [Nombre] nvarchar(max) NULL,
        [PorteroId] uniqueidentifier NOT NULL,
        [InvitacionId] uniqueidentifier NULL,
        [VisitaManualId] nvarchar(max) NULL,
        [ClaveOperacion] nvarchar(128) NULL,
        [HuellaOperacion] nvarchar(64) NOT NULL,
        CONSTRAINT [PK_RegistroAcceso] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_RegistroAcceso_Socio_SocioId] FOREIGN KEY ([SocioId]) REFERENCES [Socio] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103122806_RegistroIndividualAccesos')
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_RegistroAcceso_ClaveOperacion] ON [RegistroAcceso] ([ClaveOperacion]) WHERE [ClaveOperacion] IS NOT NULL');
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103122806_RegistroIndividualAccesos')
BEGIN
    CREATE INDEX [IX_RegistroAcceso_FechaHoraUtc_Id] ON [RegistroAcceso] ([FechaHoraUtc], [Id]);
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103122806_RegistroIndividualAccesos')
BEGIN
    CREATE INDEX [IX_RegistroAcceso_SocioId_FechaHoraUtc] ON [RegistroAcceso] ([SocioId], [FechaHoraUtc]);
END;
GO

IF NOT EXISTS(SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261103122806_RegistroIndividualAccesos')
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261103122806_RegistroIndividualAccesos', N'6.0.12');
END;
GO

COMMIT;
GO

