-- Publicación individual de RA (materias técnicas)
-- Cada RA se puede publicar por separado. Es seguro ejecutarlo más de una vez.

IF COL_LENGTH('dbo.ResultadosAprendizaje', 'Publicado') IS NULL
    ALTER TABLE dbo.ResultadosAprendizaje
        ADD Publicado bit NOT NULL CONSTRAINT DF_ResultadosAprendizaje_Publicado DEFAULT 0;
GO

IF COL_LENGTH('dbo.ResultadosAprendizaje', 'FechaPublicacion') IS NULL
    ALTER TABLE dbo.ResultadosAprendizaje ADD FechaPublicacion datetime2 NULL;
GO

-- Datos existentes: si la asignación ya publicó su nota anual, sus RA quedan como publicados
-- (con la fecha de esa publicación), igual que hace ahora el endpoint de publicar la nota anual.
UPDATE r
SET r.Publicado = 1,
    r.FechaPublicacion = p.FechaPublicacion
FROM dbo.ResultadosAprendizaje r
JOIN (
    SELECT IdAsignacionDocente, MAX(FechaPublicacion) AS FechaPublicacion
    FROM dbo.CalificacionesRA
    WHERE Publicada = 1
    GROUP BY IdAsignacionDocente
) p ON p.IdAsignacionDocente = r.IdAsignacionDocente
WHERE r.Activo = 1 AND r.Publicado = 0;
GO
