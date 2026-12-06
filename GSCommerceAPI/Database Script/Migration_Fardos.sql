-- Módulo FARDOS: cabecera + detalle por almacén/día. No mueve stock.
IF OBJECT_ID(N'Almacen.Fardo', N'U') IS NULL
BEGIN
    CREATE TABLE Almacen.Fardo (
        IdFardo INT IDENTITY(1,1) NOT NULL,
        Nombre VARCHAR(50) NOT NULL,
        IdAlmacen INT NOT NULL,
        Fecha DATE NOT NULL,
        FechaRegistro DATETIME NOT NULL CONSTRAINT DF_Fardo_FechaRegistro DEFAULT (GETDATE()),
        FechaConfirmacion DATETIME NULL,
        Estado CHAR(1) NOT NULL CONSTRAINT DF_Fardo_Estado DEFAULT ('R'), -- R=Registro, C=Confirmado
        IdUsuario INT NOT NULL,
        IdUsuarioConfirmacion INT NULL,
        IdGuiaRemision INT NULL,
        TotalUnidades INT NOT NULL CONSTRAINT DF_Fardo_TotalUnidades DEFAULT (0),
        CONSTRAINT PK_Fardo PRIMARY KEY (IdFardo),
        CONSTRAINT CK_Fardo_Estado CHECK (Estado IN ('R', 'C')),
        CONSTRAINT CK_Fardo_TotalUnidades CHECK (TotalUnidades >= 0),
        CONSTRAINT FK_Fardo_Almacen FOREIGN KEY (IdAlmacen) REFERENCES Maestros.Almacen (IdAlmacen)
    );

    CREATE NONCLUSTERED INDEX IX_Fardo_Almacen_Fecha
        ON Almacen.Fardo (IdAlmacen, Fecha);
END
GO

IF OBJECT_ID(N'Almacen.FardoDetalle', N'U') IS NULL
BEGIN
    CREATE TABLE Almacen.FardoDetalle (
        IdFardoDetalle INT IDENTITY(1,1) NOT NULL,
        IdFardo INT NOT NULL,
        IdArticulo CHAR(6) NOT NULL,
        Descripcion VARCHAR(200) NOT NULL,
        Cantidad INT NOT NULL CONSTRAINT DF_FardoDetalle_Cantidad DEFAULT (1),
        CONSTRAINT PK_FardoDetalle PRIMARY KEY (IdFardoDetalle),
        CONSTRAINT CK_FardoDetalle_Cantidad CHECK (Cantidad > 0),
        CONSTRAINT FK_FardoDetalle_Fardo FOREIGN KEY (IdFardo) REFERENCES Almacen.Fardo (IdFardo) ON DELETE CASCADE,
        CONSTRAINT FK_FardoDetalle_Articulo FOREIGN KEY (IdArticulo) REFERENCES Maestros.Articulo (IdArticulo)
    );

    CREATE UNIQUE NONCLUSTERED INDEX UX_FardoDetalle_Fardo_Articulo
        ON Almacen.FardoDetalle (IdFardo, IdArticulo);
END
GO
