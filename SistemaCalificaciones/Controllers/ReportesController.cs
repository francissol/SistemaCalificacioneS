using iText.IO.Font.Constants;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SistemaCalificaciones.Data;
using SistemaCalificaciones.Helpers;
using SistemaCalificaciones.Models;
using SistemaCalificaciones.Models;

namespace SistemaCalificaciones.Controllers;



[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Administrador, Maestro,CoordinadorPrimaria,CoordinadorSecundaria,CoordinadorPolitecnico")]
public class ReportesController : ControllerBase
{
    private readonly AppDbContext _context;

    public class CompetenciaAnualDto
    {
        public decimal? P1 { get; set; }
        public decimal? RP1 { get; set; }

        public decimal? P2 { get; set; }
        public decimal? RP2 { get; set; }

        public decimal? P3 { get; set; }
        public decimal? RP3 { get; set; }

        public decimal? P4 { get; set; }
        public decimal? RP4 { get; set; }

        public decimal? Final { get; set; }
    }
    public ReportesController(AppDbContext context)
    {
        _context = context;
    }

    [HttpGet("boletin-estudiante/{idEstudiante}")]
    public async Task<IActionResult> BoletinEstudiante(int idEstudiante)
    {
        var estudiante = await _context.Estudiantes
            .Include(e => e.Inscripciones)
                .ThenInclude(i => i.Curso)
            .Include(c => c.Centro)
            .FirstOrDefaultAsync(e => e.IdEstudiante == idEstudiante);

        if (estudiante == null)
            return NotFound("Estudiante no encontrado.");

        if (!TieneAccesoAlCentro(estudiante.CentroId))
            return Forbid();

        var calificaciones = await _context.CalificacionesPeriodo
            .Include(c => c.AsignacionDocente)
                .ThenInclude(a => a.Materia)
            .Include(c => c.PeriodoPublicacion)
            .Where(c => c.IdEstudiante == idEstudiante && c.Publicada)
            .OrderBy(c => c.AsignacionDocente.Materia.Nombre)
            .ThenBy(c => c.PeriodoPublicacion.FechaInicio)
            .Select(c => new
            {
                Materia = c.AsignacionDocente.Materia.Nombre,
                Periodo = c.PeriodoPublicacion.Nombre,
                Nota = c.NotaFinal
            })
            .ToListAsync();

        var promedio = calificaciones.Any()
            ? Math.Round(calificaciones.Average(c => c.Nota), 2)
            : 0;

        var cursoActual = estudiante.Inscripciones
            .OrderByDescending(i => i.IdInscripcion)
            .Select(i => i.Curso.Nombre)
            .FirstOrDefault();

        return Ok(new
        {
            estudiante.IdEstudiante,
            estudiante.Matricula,
            Estudiante = estudiante.Nombres + " " + estudiante.Apellidos,
            Curso = cursoActual,

            PromedioGeneral = promedio,
            Calificaciones = calificaciones
        });
    }

    [HttpGet("secundaria/curso/{idCurso}/periodo/{idPeriodoPublicacion}")]
    public async Task<IActionResult> ReporteSecundariaPorCursoPeriodo(
    int idCurso,
    int idPeriodoPublicacion)
    {
        var curso = await _context.Cursos
            .Include(c => c.Grado)
                .ThenInclude(g => g.Nivel)
                 .Include(c => c.Centro)
            .FirstOrDefaultAsync(c => c.IdCurso == idCurso);

        if (curso == null)
            return NotFound("Curso no encontrado.");

        if (!TieneAccesoAlCentro(curso.CentroId))
            return Forbid();

        if (curso.Grado.Nivel.Nombre != "Secundaria")
            return BadRequest("Este reporte solo aplica para secundaria.");

        var periodo = await _context.PeriodosPublicacion
            .FirstOrDefaultAsync(p => p.IdPeriodoPublicacion == idPeriodoPublicacion);

        if (periodo == null)
            return NotFound("Período no encontrado.");

        var estudiantes = await _context.Inscripciones
            .Include(i => i.Estudiante)
            .Where(i => i.IdCurso == idCurso && i.Estado == "Activo")
            .Select(i => i.Estudiante)
            .OrderBy(e => e.Apellidos)
            .ThenBy(e => e.Nombres)
            .ToListAsync();

        var reportes = new List<object>();

        foreach (var estudiante in estudiantes)
        {
            var calificaciones = await _context.CalificacionesCompetenciasPeriodo
                .Include(c => c.AsignacionDocente)
                    .ThenInclude(a => a.Materia)
                .Include(c => c.Competencia)
                .Where(c =>
                    c.IdEstudiante == estudiante.IdEstudiante &&
                    c.IdPeriodoPublicacion == idPeriodoPublicacion &&
                    c.Publicada &&
                    c.AsignacionDocente.IdCurso == idCurso)
                .ToListAsync();

            var materias = calificaciones
                .GroupBy(c => new
                {
                    c.IdAsignacionDocente,
                    Materia = c.AsignacionDocente.Materia.Nombre
                })
                .Select(g => new
                {
                    g.Key.Materia,
                    C1 = g.Where(x => x.Competencia.Codigo == "C1").Select(x => (decimal?)x.Promedio).FirstOrDefault(),
                    C2 = g.Where(x => x.Competencia.Codigo == "C2").Select(x => (decimal?)x.Promedio).FirstOrDefault(),
                    C3 = g.Where(x => x.Competencia.Codigo == "C3").Select(x => (decimal?)x.Promedio).FirstOrDefault(),
                    C4 = g.Where(x => x.Competencia.Codigo == "C4").Select(x => (decimal?)x.Promedio).FirstOrDefault(),
                    RC1 = Recuperacion(g, "C1"),
                    RC2 = Recuperacion(g, "C2"),
                    RC3 = Recuperacion(g, "C3"),
                    RC4 = Recuperacion(g, "C4"),
                    PromedioFinal = g.Any()
                        ? Math.Round(g.Average(x => x.NotaFinal), 2)
                        : 0
                })
                .OrderBy(x => x.Materia)
                .ToList();

            reportes.Add(new
            {
                estudiante.IdEstudiante,
                Estudiante = estudiante.Nombres + " " + estudiante.Apellidos,
                estudiante.Matricula,
                Curso = curso.Nombre,
                Grado = curso.Grado.Nombre,

                Periodo = periodo.Nombre,
                Materias = materias
            });
        }

        return Ok(new
        {
            Curso = curso.Nombre,
            Grado = curso.Grado.Nombre,
            Periodo = periodo.Nombre,
            Centro = curso.Centro?.Nombre,
            Reportes = reportes
        });
    }

    [HttpGet("calificaciones-curso")]
    public async Task<IActionResult> CalificacionesPorCurso(int idCurso, int idPeriodoPublicacion)
    {
        var curso = await _context.Cursos
            .Include(c => c.Centro)
            .FirstOrDefaultAsync(c => c.IdCurso == idCurso);

        if (curso == null)
            return NotFound("Curso no encontrado.");

        if (!TieneAccesoAlCentro(curso.CentroId))
            return Forbid();

        var estudiantes = await _context.Inscripciones
            .Include(i => i.Estudiante)
            .Where(i => i.IdCurso == idCurso && i.Estado == "Activo")
            .Select(i => i.Estudiante)
            .ToListAsync();

        var resultado = new List<object>();

        foreach (var estudiante in estudiantes)
        {
            var notas = await _context.CalificacionesPeriodo
                .Include(c => c.AsignacionDocente)
                    .ThenInclude(a => a.Materia)
                .Where(c =>
                    c.IdEstudiante == estudiante.IdEstudiante &&
                    c.IdPeriodoPublicacion == idPeriodoPublicacion &&
                    c.Publicada)
                .Select(c => new
                {
                    Materia = c.AsignacionDocente.Materia.Nombre,
                    Nota = c.NotaFinal
                })
                .ToListAsync();

            resultado.Add(new
            {
                estudiante.IdEstudiante,
                estudiante.Matricula,
                Estudiante = estudiante.Nombres + " " + estudiante.Apellidos,
                Calificaciones = notas,
                Promedio = notas.Any() ? Math.Round(notas.Average(n => n.Nota), 2) : 0
            });
        }

        return Ok(new
        {
            Curso = curso.Nombre,
            IdPeriodoPublicacion = idPeriodoPublicacion,
            Centro = curso.Centro?.Nombre,
            Estudiantes = resultado
        });
    }

    [HttpGet("secundaria/anual/curso/{idCurso}")]
    public async Task<IActionResult> ReporteAnualSecundariaPorCurso(int idCurso)
    {
        var curso = await _context.Cursos
            .Include(c => c.Grado)
                .ThenInclude(g => g.Nivel)
                 .Include(c => c.Centro)
            .FirstOrDefaultAsync(c => c.IdCurso == idCurso);

        if (curso == null)
            return NotFound("Curso no encontrado.");

        if (!TieneAccesoAlCentro(curso.CentroId))
            return Forbid();

        if (curso.Grado.Nivel.Nombre != "Secundaria")
            return BadRequest("Este reporte solo aplica para secundaria.");

        var estudiantes = await _context.Inscripciones
            .Include(i => i.Estudiante)
            .Where(i =>
                i.IdCurso == idCurso &&
                i.Estado == "Activo")
            .Select(i => i.Estudiante)
            .OrderBy(e => e.Apellidos)
            .ThenBy(e => e.Nombres)
            .ToListAsync();

        var reportes = new List<object>();

        foreach (var estudiante in estudiantes)
        {
            var calificaciones = await _context.CalificacionesCompetenciasPeriodo
                .Include(c => c.AsignacionDocente)
                    .ThenInclude(a => a.Materia)
                .Include(c => c.Competencia)
                .Include(c => c.PeriodoPublicacion)
                .Where(c =>
                    c.IdEstudiante == estudiante.IdEstudiante &&
                    c.AsignacionDocente.IdCurso == idCurso &&
                    c.Publicada)
                .ToListAsync();

            var materias = calificaciones
                .GroupBy(c => new
                {
                    c.IdAsignacionDocente,
                    Materia = c.AsignacionDocente.Materia.Nombre
                })
                .Select(g =>
                {
                    decimal? pc1 = PromedioCompetencia(g.ToList(), "C1");
                    decimal? pc2 = PromedioCompetencia(g.ToList(), "C2");
                    decimal? pc3 = PromedioCompetencia(g.ToList(), "C3");
                    decimal? pc4 = PromedioCompetencia(g.ToList(), "C4");

                    var valores = new List<decimal?> { pc1, pc2, pc3, pc4 }
                        .Where(x => x.HasValue)
                        .Select(x => x!.Value)
                        .ToList();

                    var finalArea = valores.Any()
                        ? Math.Round(valores.Average(), 2)
                        : 0;

                    return new
                    {
                        g.Key.Materia,
                        PC1 = pc1,
                        PC2 = pc2,
                        PC3 = pc3,
                        PC4 = pc4,
                        FinalArea = finalArea
                    };
                })
                .OrderBy(x => x.Materia)
                .ToList();

            reportes.Add(new
            {
                estudiante.IdEstudiante,
                Estudiante = estudiante.Nombres + " " + estudiante.Apellidos,
                estudiante.Matricula,
                Curso = curso.Nombre,
                Grado = curso.Grado.Nombre,
                Materias = materias
            });
        }

        return Ok(new
        {
            Curso = curso.Nombre,
            Grado = curso.Grado.Nombre,
            Centro = curso.Centro?.Nombre,
            Reportes = reportes
        });
    }

    private decimal? PromedioCompetencia(
        List<CalificacionCompetenciaPeriodo> calificaciones,
        string codigoCompetencia)
    {
        var notas = calificaciones
            .Where(c => c.Competencia.Codigo == codigoCompetencia)
            .Select(c => c.NotaFinal)
            .ToList();

        if (!notas.Any())
            return null;

        return Math.Round(notas.Average(), 2);
    }

    // Valor que se muestra en la columna de recuperación (RC/RP) de los reportes:
    // la nota de la competencia más lo que sacó en la recuperación (ej.: 60 + 20 = 80).
    // Null si la competencia no tuvo recuperación.
    private static decimal? Recuperacion(
        IEnumerable<CalificacionCompetenciaPeriodo> calificaciones,
        string codigoCompetencia)
    {
        return NotaRecuperacionReporte(calificaciones
            .FirstOrDefault(c => c.Competencia.Codigo == codigoCompetencia));
    }

    private static decimal? NotaRecuperacionReporte(CalificacionCompetenciaPeriodo? calificacion)
    {
        return calificacion?.NotaRecuperacion.HasValue == true
            ? calificacion.NotaFinal
            : null;
    }

    private static decimal? FinalCompetencia(
        IEnumerable<CalificacionCompetenciaPeriodo> calificaciones,
        string codigoCompetencia)
    {
        return calificaciones
            .FirstOrDefault(c => c.Competencia.Codigo == codigoCompetencia)
            ?.NotaFinal;
    }

    [HttpGet("primaria/curso/{idCurso}/periodo/{idPeriodoPublicacion}")]
    public async Task<IActionResult> ReportePrimariaPorCursoPeriodo(
    int idCurso,
    int idPeriodoPublicacion)
    {
        var curso = await _context.Cursos
            .Include(c => c.Grado)
                .ThenInclude(g => g.Nivel)
                 .Include(c => c.Centro)
            .FirstOrDefaultAsync(c => c.IdCurso == idCurso);

        if (curso == null)
            return NotFound("Curso no encontrado.");

        if (!TieneAccesoAlCentro(curso.CentroId))
            return Forbid();

        if (!curso.Grado.Nivel.UsaCompetencias)
            return BadRequest("Este reporte solo aplica para primaria.");

        var periodo = await _context.PeriodosPublicacion
            .FirstOrDefaultAsync(p => p.IdPeriodoPublicacion == idPeriodoPublicacion);

        if (periodo == null)
            return NotFound("Período no encontrado.");

        var estudiantes = await _context.Inscripciones
            .Include(i => i.Estudiante)
            .Where(i => i.IdCurso == idCurso && i.Estado == "Activo")
            .Select(i => i.Estudiante)
            .OrderBy(e => e.Apellidos)
            .ThenBy(e => e.Nombres)
            .ToListAsync();

        var reportes = new List<object>();

        foreach (var estudiante in estudiantes)
        {
            var calificaciones = await _context.CalificacionesCompetenciasPeriodo
                .Include(c => c.AsignacionDocente)
                    .ThenInclude(a => a.Materia)
                .Include(c => c.Competencia)
                .Where(c =>
                    c.IdEstudiante == estudiante.IdEstudiante &&
                    c.IdPeriodoPublicacion == idPeriodoPublicacion &&
                    c.Publicada &&
                    c.AsignacionDocente.IdCurso == idCurso)
                .ToListAsync();

            var materias = calificaciones
                .GroupBy(c => new
                {
                    c.IdAsignacionDocente,
                    Materia = c.AsignacionDocente.Materia.Nombre
                })
                .Select(g => new
                {
                    g.Key.Materia,
                    C1 = g.Where(x => x.Competencia.Codigo == "C1")
                          .Select(x => (decimal?)x.Promedio)
                          .FirstOrDefault(),
                    C2 = g.Where(x => x.Competencia.Codigo == "C2")
                          .Select(x => (decimal?)x.Promedio)
                          .FirstOrDefault(),
                    C3 = g.Where(x => x.Competencia.Codigo == "C3")
                          .Select(x => (decimal?)x.Promedio)
                          .FirstOrDefault(),
                    RC1 = Recuperacion(g, "C1"),
                    RC2 = Recuperacion(g, "C2"),
                    RC3 = Recuperacion(g, "C3"),
                    PromedioFinal = g.Any()
                        ? Math.Round(g.Average(x => x.NotaFinal), 2)
                        : 0
                })
                .OrderBy(x => x.Materia)
                .ToList();

            reportes.Add(new
            {
                estudiante.IdEstudiante,
                Estudiante = estudiante.Nombres + " " + estudiante.Apellidos,
                estudiante.Matricula,
                Curso = curso.Nombre,
                Grado = curso.Grado.Nombre,
                Periodo = periodo.Nombre,
                Materias = materias
            });
        }

        return Ok(new
        {
            Curso = curso.Nombre,
            Grado = curso.Grado.Nombre,
            Periodo = periodo.Nombre,
            Centro = curso.Centro?.Nombre,
            Reportes = reportes
        });
    }

    [HttpGet("maestros-pendientes")]
    public async Task<IActionResult> MaestrosPendientes(int idPeriodoPublicacion)
    {
        var periodo = await _context.PeriodosPublicacion.FindAsync(idPeriodoPublicacion);

        if (periodo == null)
            return NotFound("Período no encontrado.");

        var nivelCoordinador = NivelHelper.ObtenerNivelPorRol(User);

        var query = _context.AsignacionesDocentes
            .Include(a => a.Maestro)
            .Include(a => a.Curso)
                .ThenInclude(c => c.Centro)
            .Include(a => a.Curso)
                .ThenInclude(c => c.Grado)
                    .ThenInclude(g => g.Nivel)
            .Include(a => a.Materia)
            .Where(a => a.IdAnioEscolar == periodo.IdAnioEscolar && a.Activo)
            .AsQueryable();

        if (nivelCoordinador != null)
        {
            query = query.Where(a => a.Curso.Grado.Nivel.Nombre == nivelCoordinador);
        }

        var rolMaestrosPendientes = User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
        if (rolMaestrosPendientes != "Administrador")
        {
            var idCentroClaim = User.FindFirst("IdCentro")?.Value;

            if (!int.TryParse(idCentroClaim, out int idCentro))
                return Forbid();

            query = query.Where(a => a.Curso.CentroId == idCentro);
        }

        var asignaciones = await query.ToListAsync();

        var resultado = new List<object>();

        foreach (var asignacion in asignaciones)
        {
            var estudiantesActivos = _context.Inscripciones
                .Where(i =>
                    i.IdCurso == asignacion.IdCurso &&
                    i.IdAnioEscolar == asignacion.IdAnioEscolar &&
                    i.Estado == "Activo")
                .Select(i => i.IdEstudiante);

            var totalEstudiantes = await estudiantesActivos.Distinct().CountAsync();

            // Se cuentan ESTUDIANTES con nota publicada (no filas): en competencias hay una fila
            // por estudiante y competencia, así que contar filas daba "Completado" antes de tiempo.
            // Las materias técnicas no publican por período: TotalPublicadas es su nota anual (CalificacionesRA);
            // su avance se mide por RA publicados (ver abajo).
            var totalPublicadas = asignacion.Materia.EsTecnica
                ? await _context.CalificacionesRA
                    .Where(c =>
                        c.IdAsignacionDocente == asignacion.IdAsignacionDocente &&
                        c.Publicada &&
                        estudiantesActivos.Contains(c.IdEstudiante))
                    .Select(c => c.IdEstudiante)
                    .Distinct()
                    .CountAsync()
                : await _context.CalificacionesCompetenciasPeriodo
                    .Where(c =>
                        c.IdAsignacionDocente == asignacion.IdAsignacionDocente &&
                        c.IdPeriodoPublicacion == idPeriodoPublicacion &&
                        c.Publicada &&
                        estudiantesActivos.Contains(c.IdEstudiante))
                    .Select(c => c.IdEstudiante)
                    .Distinct()
                    .CountAsync();

            var completo = totalEstudiantes > 0 && totalPublicadas >= totalEstudiantes;

            // Materias técnicas: cada RA se publica por separado (sin fechas). Están al día cuando
            // todos sus RA están publicados, o cuando ya publicaron la nota anual.
            int? totalRA = null, raPublicados = null;

            if (asignacion.Materia.EsTecnica)
            {
                var ras = await _context.ResultadosAprendizaje
                    .Where(r => r.IdAsignacionDocente == asignacion.IdAsignacionDocente && r.Activo)
                    .Select(r => r.Publicado)
                    .ToListAsync();

                totalRA = ras.Count;
                raPublicados = completo ? ras.Count : ras.Count(p => p);
                completo = completo || (totalRA > 0 && raPublicados == totalRA);
            }

            resultado.Add(new
            {
                Maestro = asignacion.Maestro.Nombres + " " + asignacion.Maestro.Apellidos,
                Curso = asignacion.Curso.Nombre,
                Grado = asignacion.Curso.Grado.Nombre,
                Nivel = asignacion.Curso.Grado.Nivel.Nombre,
                Materia = asignacion.Materia.Nombre,
                // "RA" = materia técnica (publicación anual); "Competencias" = publicación por período
                TipoCalificacion = asignacion.Materia.EsTecnica ? "RA" : "Competencias",
                TotalEstudiantes = totalEstudiantes,
                TotalPublicadas = totalPublicadas,
                // Solo materias técnicas (null en competencias)
                TotalRA = totalRA,
                RAPublicados = raPublicados,
                Estado = completo ? "Completado" : "Pendiente"
            });
        }

        var completadas = resultado.Count(r =>
            r.GetType().GetProperty("Estado")?.GetValue(r)?.ToString() == "Completado");

        var pendientes = resultado.Count(r =>
            r.GetType().GetProperty("Estado")?.GetValue(r)?.ToString() == "Pendiente");

        return Ok(new
        {
            Periodo = periodo.Nombre,
            Nivel = nivelCoordinador ?? "Todos",
            TotalAsignaciones = resultado.Count,
            Completadas = completadas,
            Pendientes = pendientes,
            Detalle = resultado
        });
    }


    [HttpGet("primaria/anual/curso/{idCurso}")]
    public async Task<IActionResult> ReporteAnualPrimariaPorCurso(int idCurso)
    {
        var curso = await _context.Cursos
            .Include(c => c.Grado)
                .ThenInclude(g => g.Nivel)
                 .Include(c => c.Centro)
            .FirstOrDefaultAsync(c => c.IdCurso == idCurso);

        if (curso == null)
            return NotFound("Curso no encontrado.");

        if (!TieneAccesoAlCentro(curso.CentroId))
            return Forbid();

        if (!curso.Grado.Nivel.UsaCompetencias)
            return BadRequest("Este reporte solo aplica para primaria.");

        var estudiantes = await _context.Inscripciones
            .Include(i => i.Estudiante)
            .Where(i => i.IdCurso == idCurso && i.Estado == "Activo")
            .Select(i => i.Estudiante)
            .OrderBy(e => e.Apellidos)
            .ThenBy(e => e.Nombres)
            .ToListAsync();

        var reportes = new List<object>();

        foreach (var estudiante in estudiantes)
        {
            var calificaciones = await _context.CalificacionesCompetenciasPeriodo
                .Include(c => c.AsignacionDocente)
                    .ThenInclude(a => a.Materia)
                .Include(c => c.Competencia)
                .Include(c => c.PeriodoPublicacion)
                .Where(c =>
                    c.IdEstudiante == estudiante.IdEstudiante &&
                    c.AsignacionDocente.IdCurso == idCurso &&
                    c.Publicada)
                .ToListAsync();

            var materias = calificaciones
                .GroupBy(c => new
                {
                    c.IdAsignacionDocente,
                    Materia = c.AsignacionDocente.Materia.Nombre
                })
                .Select(g =>
                {
                    var lista = g.ToList();

                    var c1 = ConstruirCompetenciaAnual(lista, "C1");
                    var c2 = ConstruirCompetenciaAnual(lista, "C2");
                    var c3 = ConstruirCompetenciaAnual(lista, "C3");

                    var finales = new List<decimal?>
                    {
                    c1.Final,
                    c2.Final,
                    c3.Final
                    }
                    .Where(x => x.HasValue)
                    .Select(x => x!.Value)
                    .ToList();

                    var finalArea = finales.Any()
                        ? Math.Round(finales.Average(), 2)
                        : 0;

                    return new
                    {
                        g.Key.Materia,
                        C1 = c1,
                        C2 = c2,
                        C3 = c3,
                        FinalArea = finalArea
                    };
                })
                .OrderBy(x => x.Materia)
                .ToList();

            reportes.Add(new
            {
                estudiante.IdEstudiante,
                Estudiante = estudiante.Nombres + " " + estudiante.Apellidos,
                estudiante.Matricula,
                Curso = curso.Nombre,
                Grado = curso.Grado.Nombre,
                Materias = materias
            });
        }

        return Ok(new
        {
            Curso = curso.Nombre,
            Grado = curso.Grado.Nombre,
            Centro = curso.Centro?.Nombre,
            Reportes = reportes
        });
    }


    [HttpGet("politecnico/curso/{idCurso}/periodo/{idPeriodoPublicacion}")]
    public async Task<IActionResult> ReportePolitecnicoCursoPeriodo(
    int idCurso,
    int idPeriodoPublicacion)
    {
        var curso = await _context.Cursos
            .Include(c => c.Grado)
                .ThenInclude(g => g.Nivel)
                    .Include(c => c.Centro)
            .FirstOrDefaultAsync(c => c.IdCurso == idCurso);

        if (curso == null)
            return NotFound("Curso no encontrado.");

        if (!TieneAccesoAlCentro(curso.CentroId))
            return Forbid();

        var periodo = await _context.PeriodosPublicacion
            .FirstOrDefaultAsync(p => p.IdPeriodoPublicacion == idPeriodoPublicacion);

        if (periodo == null)
            return NotFound("Período no encontrado.");

        var estudiantes = await _context.Inscripciones
            .Include(i => i.Estudiante)
            .Where(i =>
                i.IdCurso == idCurso &&
                i.Estado == "Activo")
            .Select(i => i.Estudiante)
            .OrderBy(e => e.Nombres)
            .ToListAsync();

        var asignaciones = await _context.AsignacionesDocentes
            .Include(a => a.Materia)
            .Where(a =>
                a.IdCurso == idCurso &&
                a.Activo)
            .ToListAsync();

        var asignacionesNormales = asignaciones
            .Where(a => !a.Materia.EsTecnica)
            .ToList();

        var asignacionesTecnicas = asignaciones
            .Where(a => a.Materia.EsTecnica)
            .ToList();

        var reportes = new List<object>();

        foreach (var estudiante in estudiantes)
        {
            var materiasNormales = new List<object>();

            foreach (var asignacion in asignacionesNormales)
            {
                var calificaciones = await _context.CalificacionesCompetenciasPeriodo
                    .Include(c => c.Competencia)
                    .Where(c =>
                        c.IdEstudiante == estudiante.IdEstudiante &&
                        c.IdAsignacionDocente == asignacion.IdAsignacionDocente &&
                        c.IdPeriodoPublicacion == idPeriodoPublicacion &&
                        c.Publicada)
                    .ToListAsync();

                decimal? c1 = calificaciones
                    .FirstOrDefault(c => c.Competencia.Codigo == "C1")
                    ?.Promedio;

                decimal? c2 = calificaciones
                    .FirstOrDefault(c => c.Competencia.Codigo == "C2")
                    ?.Promedio;

                decimal? c3 = calificaciones
                    .FirstOrDefault(c => c.Competencia.Codigo == "C3")
                    ?.Promedio;

                decimal? c4 = calificaciones
                    .FirstOrDefault(c => c.Competencia.Codigo == "C4")
                    ?.Promedio;

                // El promedio de la materia usa la nota final (nota + recuperación)
                var valores = new List<decimal?>
                    {
                        FinalCompetencia(calificaciones, "C1"),
                        FinalCompetencia(calificaciones, "C2"),
                        FinalCompetencia(calificaciones, "C3"),
                        FinalCompetencia(calificaciones, "C4")
                    }
                    .Where(x => x.HasValue)
                    .Select(x => x!.Value)
                    .ToList();

                decimal? promedioFinal = valores.Any()
                    ? Math.Round(valores.Average(), 2)
                    : null;

                materiasNormales.Add(new
                {
                    Materia = asignacion.Materia.Nombre,
                    C1 = c1,
                    C2 = c2,
                    C3 = c3,
                    C4 = c4,
                    RC1 = Recuperacion(calificaciones, "C1"),
                    RC2 = Recuperacion(calificaciones, "C2"),
                    RC3 = Recuperacion(calificaciones, "C3"),
                    RC4 = Recuperacion(calificaciones, "C4"),
                    PromedioFinal = promedioFinal
                });
            }

            var materiasTecnicas = new List<object>();

            foreach (var asignacion in asignacionesTecnicas)
            {
                var ras = await _context.ResultadosAprendizaje
                    .Where(r =>
                        r.IdAsignacionDocente == asignacion.IdAsignacionDocente &&
                        r.Activo)
                    .OrderBy(r => r.IdResultadoAprendizaje)
                    .Take(12)
                    .ToListAsync();

                var valoresRA = new decimal?[12];

                // Igual que las demás materias: solo se muestran notas RA publicadas.
                var raPublicada = await _context.CalificacionesRA
                    .AnyAsync(c =>
                        c.IdAsignacionDocente == asignacion.IdAsignacionDocente &&
                        c.IdEstudiante == estudiante.IdEstudiante &&
                        c.Publicada);

                for (int i = 0; i < ras.Count && i < 12; i++)
                {
                    var ra = ras[i];

                    // Cada RA se muestra si se publicó individualmente o si la nota anual está publicada.
                    if (!raPublicada && !ra.Publicado)
                        continue;

                    var actividades = await _context.ActividadesCompetencias
                        .Where(a =>
                            a.IdResultadoAprendizaje == ra.IdResultadoAprendizaje &&
                            a.Activa)
                        .Select(a => a.IdActividadCompetencia)
                        .ToListAsync();

                    var notas = await _context.NotasCompetencias
                        .Where(n =>
                            actividades.Contains(n.IdActividadCompetencia) &&
                            n.IdEstudiante == estudiante.IdEstudiante)
                        .Select(n => n.Nota)
                        .ToListAsync();

                    if (notas.Any())
                    {
                        var notaRA = notas.Sum();

                        if (notaRA > ra.ValorMaximo)
                            notaRA = ra.ValorMaximo;

                        valoresRA[i] = Math.Round(notaRA, 2);
                    }
                }

                decimal? totalTecnico = raPublicada
                    ? valoresRA
                        .Where(x => x.HasValue)
                        .Select(x => x!.Value)
                        .Sum()
                    : null;

                materiasTecnicas.Add(new
                {
                    Materia = asignacion.Materia.Nombre,
                    RA1 = valoresRA[0],
                    RA2 = valoresRA[1],
                    RA3 = valoresRA[2],
                    RA4 = valoresRA[3],
                    RA5 = valoresRA[4],
                    RA6 = valoresRA[5],
                    RA7 = valoresRA[6],
                    RA8 = valoresRA[7],
                    RA9 = valoresRA[8],
                    RA10 = valoresRA[9],
                    RA11 = valoresRA[10],
                    RA12 = valoresRA[11],
                    Total = totalTecnico
                });
            }

            reportes.Add(new
            {
                estudiante.IdEstudiante,
                Estudiante = estudiante.Nombres + " " + estudiante.Apellidos,
                MateriasNormales = materiasNormales,
                MateriasTecnicas = materiasTecnicas
            });
        }

        return Ok(new
        {
            Curso = curso.Nombre,
            Grado = curso.Grado.Nombre,
            Nivel = curso.Grado.Nivel.Nombre,
            Centro = curso.Centro?.Nombre,
            Periodo = periodo.Nombre,
            Reportes = reportes
        });
    }


    [HttpGet("secundaria/anual/curso/{idCurso}/pdf")]
    public async Task<IActionResult> ReporteAnualSecundariaPdf(int idCurso)
    {
        var datos = await GenerarDatosReporteAnualSecundaria(idCurso);

        if (datos == null)
            return NotFound("No se encontraron datos para el reporte.");

        var templatePath = Path.Combine(
            Directory.GetCurrentDirectory(),
            "Templates",
            "Secundaria",
            "3ro.pdf"
        );

        if (!System.IO.File.Exists(templatePath))
            return NotFound("No se encontró la plantilla PDF de 3ro.");

        using var output = new MemoryStream();
        using var writer = new PdfWriter(output);
        using var pdfFinal = new PdfDocument(writer);

        var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
        var fontBold = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);

        foreach (var reporte in datos.Reportes)
        {
            using var reader = new PdfReader(templatePath);
            using var templatePdf = new PdfDocument(reader);

            templatePdf.CopyPagesTo(1, 1, pdfFinal);

            var page = pdfFinal.GetLastPage();
            var canvas = new PdfCanvas(page);

            // Nombre estudiante
            Escribir(canvas, fontBold, "PRUEBA TEXTO", 100, 550, 20);
            Escribir(canvas, fontBold, reporte.Estudiante, 250, 500, 10);

            // Datos materias


            float y = 382;

            foreach (var materia in reporte.Materias)
            {
                Escribir(canvas, font, FormatoNota(materia.PC1), 205, y, 9);
                Escribir(canvas, font, FormatoNota(materia.PC2), 240, y, 9);
                Escribir(canvas, font, FormatoNota(materia.PC3), 275, y, 9);
                Escribir(canvas, font, FormatoNota(materia.PC4), 310, y, 9);
                Escribir(canvas, fontBold, FormatoNota(materia.FinalArea), 350, y, 9);

                y -= 20;
            }
        }

        pdfFinal.Close();

        return File(
            output.ToArray(),
            "application/pdf",
            $"Reporte_Anual_Secundaria_3ro_Curso_{idCurso}.pdf"
        );
    }

    [HttpGet("politecnico/anual/curso/{idCurso}")]
    public async Task<IActionResult> ReporteAnualPolitecnicoPorCurso(int idCurso)
    {
        var curso = await _context.Cursos
            .Include(c => c.Grado)
                .ThenInclude(g => g.Nivel)
                .Include(c => c.Centro)
            .FirstOrDefaultAsync(c => c.IdCurso == idCurso);

        if (curso == null)
            return NotFound("Curso no encontrado.");

        if (!TieneAccesoAlCentro(curso.CentroId))
            return Forbid();

        var estudiantes = await _context.Inscripciones
            .Include(i => i.Estudiante)
            .Where(i => i.IdCurso == idCurso && i.Estado == "Activo")
            .Select(i => i.Estudiante)
            .OrderBy(e => e.Apellidos)
            .ThenBy(e => e.Nombres)
            .ToListAsync();

        var asignaciones = await _context.AsignacionesDocentes
            .Include(a => a.Materia)
            .Where(a => a.IdCurso == idCurso && a.Activo)
            .ToListAsync();

        var asignacionesNormales = asignaciones
            .Where(a => !a.Materia.EsTecnica)
            .ToList();

        var asignacionesTecnicas = asignaciones
            .Where(a => a.Materia.EsTecnica)
            .ToList();

        var reportes = new List<object>();

        foreach (var estudiante in estudiantes)
        {
            var materiasNormales = new List<object>();

            foreach (var asignacion in asignacionesNormales)
            {
                var calificaciones = await _context.CalificacionesCompetenciasPeriodo
                    .Include(c => c.Competencia)
                    .Where(c =>
                        c.IdEstudiante == estudiante.IdEstudiante &&
                        c.IdAsignacionDocente == asignacion.IdAsignacionDocente &&
                        c.Publicada)
                    .ToListAsync();

                decimal? pc1 = PromedioCompetencia(calificaciones, "C1");
                decimal? pc2 = PromedioCompetencia(calificaciones, "C2");
                decimal? pc3 = PromedioCompetencia(calificaciones, "C3");
                decimal? pc4 = PromedioCompetencia(calificaciones, "C4");

                var valores = new List<decimal?> { pc1, pc2, pc3, pc4 }
                    .Where(x => x.HasValue)
                    .Select(x => x!.Value)
                    .ToList();

                var finalArea = valores.Any()
                    ? Math.Round(valores.Average(), 2)
                    : 0;

                materiasNormales.Add(new
                {
                    Materia = asignacion.Materia.Nombre,
                    PC1 = pc1,
                    PC2 = pc2,
                    PC3 = pc3,
                    PC4 = pc4,
                    FinalArea = finalArea
                });
            }

            var materiasTecnicas = new List<object>();

            foreach (var asignacion in asignacionesTecnicas)
            {
                var ras = await _context.ResultadosAprendizaje
                    .Where(r =>
                        r.IdAsignacionDocente == asignacion.IdAsignacionDocente &&
                        r.Activo)
                    .OrderBy(r => r.Codigo)
                    .Take(12)
                    .ToListAsync();

                var valoresRA = new decimal?[12];

                // Igual que las demás materias: solo se muestran notas RA publicadas.
                var raPublicada = await _context.CalificacionesRA
                    .AnyAsync(c =>
                        c.IdAsignacionDocente == asignacion.IdAsignacionDocente &&
                        c.IdEstudiante == estudiante.IdEstudiante &&
                        c.Publicada);

                for (int i = 0; i < ras.Count && i < 12; i++)
                {
                    var ra = ras[i];

                    // Cada RA se muestra si se publicó individualmente o si la nota anual está publicada.
                    if (!raPublicada && !ra.Publicado)
                        continue;

                    var actividadesIds = await _context.ActividadesCompetencias
                        .Where(a =>
                            a.IdResultadoAprendizaje == ra.IdResultadoAprendizaje &&
                            a.Activa)
                        .Select(a => a.IdActividadCompetencia)
                        .ToListAsync();

                    var notaRA = await _context.NotasCompetencias
                        .Where(n =>
                            actividadesIds.Contains(n.IdActividadCompetencia) &&
                            n.IdEstudiante == estudiante.IdEstudiante)
                        .SumAsync(n => (decimal?)n.Nota) ?? 0;

                    if (notaRA > ra.ValorMaximo)
                        notaRA = ra.ValorMaximo;

                    if (notaRA > 0)
                        valoresRA[i] = Math.Round(notaRA, 2);
                }

                decimal? totalTecnico = raPublicada
                    ? valoresRA
                        .Where(x => x.HasValue)
                        .Select(x => x!.Value)
                        .Sum()
                    : null;

                materiasTecnicas.Add(new
                {
                    Materia = asignacion.Materia.Nombre,
                    RA1 = valoresRA[0],
                    RA2 = valoresRA[1],
                    RA3 = valoresRA[2],
                    RA4 = valoresRA[3],
                    RA5 = valoresRA[4],
                    RA6 = valoresRA[5],
                    RA7 = valoresRA[6],
                    RA8 = valoresRA[7],
                    RA9 = valoresRA[8],
                    RA10 = valoresRA[9],
                    RA11 = valoresRA[10],
                    RA12 = valoresRA[11],
                    Total = totalTecnico
                });
            }

            reportes.Add(new
            {
                estudiante.IdEstudiante,
                Estudiante = estudiante.Nombres + " " + estudiante.Apellidos,
                estudiante.Matricula,
                Curso = curso.Nombre,
                Grado = curso.Grado.Nombre,
                MateriasNormales = materiasNormales,
                MateriasTecnicas = materiasTecnicas
            });
        }

        return Ok(new
        {
            Curso = curso.Nombre,
            Grado = curso.Grado.Nombre,
            Nivel = curso.Grado.Nivel.Nombre,
            Centro = curso.Centro?.Nombre,
            Reportes = reportes
        });
    }

    [HttpGet("observaciones-estudiante/{idEstudiante}")]
    public async Task<IActionResult> ObservacionesEstudiante(int idEstudiante)
    {
        var estudiante = await _context.Estudiantes.FindAsync(idEstudiante);

        if (estudiante == null)
            return NotFound("Estudiante no encontrado.");

        if (!TieneAccesoAlCentro(estudiante.CentroId))
            return Forbid();

        var observaciones = await _context.Observaciones
            .Include(o => o.AsignacionDocente)
                .ThenInclude(a => a.Materia)
            .Include(o => o.PeriodoPublicacion)
            .Where(o => o.IdEstudiante == idEstudiante)
            .OrderByDescending(o => o.FechaRegistro)
            .Select(o => new
            {
                Materia = o.AsignacionDocente.Materia.Nombre,
                Periodo = o.PeriodoPublicacion.Nombre,
                o.Tipo,
                o.Comentario,
                o.FechaRegistro
            })
            .ToListAsync();

        return Ok(new
        {
            Estudiante = estudiante.Nombres + " " + estudiante.Apellidos,
            Observaciones = observaciones
        });



    }
    private CompetenciaAnualDto ConstruirCompetenciaAnual(
    List<CalificacionCompetenciaPeriodo> calificaciones,
    string codigoCompetencia)
    {
        var notas = calificaciones
            .Where(c => c.Competencia.Codigo == codigoCompetencia)
            .Select(c => new
            {
                Periodo = c.PeriodoPublicacion.Nombre.ToLower(),
                c.Promedio,
                // RP = nota + recuperación (ej.: 60 + 20 = 80); null si no tuvo recuperación
                RP = NotaRecuperacionReporte(c),
                c.NotaFinal
            })
            .ToList();

        var n1 = notas.FirstOrDefault(n => n.Periodo.Contains("primer"));
        var n2 = notas.FirstOrDefault(n => n.Periodo.Contains("segundo"));
        var n3 = notas.FirstOrDefault(n => n.Periodo.Contains("tercer"));
        var n4 = notas.FirstOrDefault(n => n.Periodo.Contains("cuarto"));

        decimal? p1 = n1?.Promedio;
        decimal? p2 = n2?.Promedio;
        decimal? p3 = n3?.Promedio;
        decimal? p4 = n4?.Promedio;

        // El promedio anual usa la nota final de cada período (nota + recuperación)
        var valores = new List<decimal?> { n1?.NotaFinal, n2?.NotaFinal, n3?.NotaFinal, n4?.NotaFinal }
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .ToList();

        decimal? final = valores.Any()
            ? Math.Round(valores.Average(), 2)
            : null;
        return new CompetenciaAnualDto
        {
            P1 = p1,
            RP1 = n1?.RP,

            P2 = p2,
            RP2 = n2?.RP,

            P3 = p3,
            RP3 = n3?.RP,

            P4 = p4,
            RP4 = n4?.RP,

            Final = final
        };
    }

    private static void Escribir(
    PdfCanvas canvas,
    PdfFont font,
    string texto,
    float x,
    float y,
    float size)
    {
        canvas.BeginText();
        canvas.SetFontAndSize(font, size);
        canvas.MoveText(x, y);
        canvas.ShowText(texto ?? "");
        canvas.EndText();
    }

    private static string FormatoNota(decimal? nota)
    {
        if (!nota.HasValue)
            return "";

        return Math.Round(nota.Value, 0).ToString();
    }


    private class ReporteAnualSecundariaData
    {
        public string Curso { get; set; } = "";
        public string Grado { get; set; } = "";
        public List<ReporteAnualEstudianteData> Reportes { get; set; } = new();
    }

    private class ReporteAnualEstudianteData
    {
        public int IdEstudiante { get; set; }
        public string Estudiante { get; set; } = "";
        public string Matricula { get; set; } = "";
        public List<ReporteAnualMateriaData> Materias { get; set; } = new();
    }

    private class ReporteAnualMateriaData
    {
        public string Materia { get; set; } = "";
        public decimal? PC1 { get; set; }
        public decimal? PC2 { get; set; }
        public decimal? PC3 { get; set; }
        public decimal? PC4 { get; set; }
        public decimal FinalArea { get; set; }
    }


    private async Task<ReporteAnualSecundariaData?> GenerarDatosReporteAnualSecundaria(int idCurso)
    {
        var curso = await _context.Cursos
            .Include(c => c.Grado)
                .ThenInclude(g => g.Nivel)
                 .Include(c => c.Centro)
            .FirstOrDefaultAsync(c => c.IdCurso == idCurso);

        if (curso == null)
            return null;

        var estudiantes = await _context.Inscripciones
            .Include(i => i.Estudiante)
            .Where(i =>
                i.IdCurso == idCurso &&
                i.Estado == "Activo")
            .Select(i => i.Estudiante)
            .OrderBy(e => e.Apellidos)
            .ThenBy(e => e.Nombres)
            .ToListAsync();

        var resultado = new ReporteAnualSecundariaData
        {
            Curso = curso.Nombre,

            Grado = curso.Grado.Nombre
        };

        foreach (var estudiante in estudiantes)
        {
            var calificaciones = await _context.CalificacionesCompetenciasPeriodo
                .Include(c => c.AsignacionDocente)
                    .ThenInclude(a => a.Materia)
                .Include(c => c.Competencia)
                .Include(c => c.PeriodoPublicacion)
                .Where(c =>
                    c.IdEstudiante == estudiante.IdEstudiante &&
                    c.AsignacionDocente.IdCurso == idCurso &&
                    c.Publicada)
                .ToListAsync();

            var materias = calificaciones
                .GroupBy(c => new
                {
                    c.IdAsignacionDocente,
                    Materia = c.AsignacionDocente.Materia.Nombre
                })
                .Select(g =>
                {
                    decimal? pc1 = PromedioCompetencia(g.ToList(), "C1");
                    decimal? pc2 = PromedioCompetencia(g.ToList(), "C2");
                    decimal? pc3 = PromedioCompetencia(g.ToList(), "C3");
                    decimal? pc4 = PromedioCompetencia(g.ToList(), "C4");

                    var valores = new List<decimal?> { pc1, pc2, pc3, pc4 }
                        .Where(x => x.HasValue)
                        .Select(x => x!.Value)
                        .ToList();

                    var finalArea = valores.Any()
                        ? Math.Round(valores.Average(), 0)
                        : 0;

                    return new ReporteAnualMateriaData
                    {
                        Materia = g.Key.Materia,
                        PC1 = pc1,
                        PC2 = pc2,
                        PC3 = pc3,
                        PC4 = pc4,
                        FinalArea = finalArea
                    };
                })
                .OrderBy(x => x.Materia)
                .ToList();

            resultado.Reportes.Add(new ReporteAnualEstudianteData
            {
                IdEstudiante = estudiante.IdEstudiante,
                Estudiante = estudiante.Nombres + " " + estudiante.Apellidos,

                Matricula = estudiante.Matricula,
                Materias = materias
            });
        }

        return resultado;
    }




    // Reporte de evaluación por período (formato físico de la escuela), para coordinación.
    // Usa la misma fuente que el reporte anual: CalificacionesCompetenciasPeriodo publicadas.
    // El valor de cada competencia es la nota final del período (nota + recuperación si la tuvo),
    // es decir, lo mismo que el anual usa para su promedio. Excluye materias técnicas (RA).
    [HttpGet("evaluacion-periodo")]
    [Authorize(Roles = "Administrador,CoordinadorPrimaria,CoordinadorSecundaria,CoordinadorPolitecnico")]
    public async Task<IActionResult> ReporteEvaluacionPeriodo(int idCurso, int idPeriodoPublicacion)
    {
        var curso = await _context.Cursos
            .Include(c => c.Grado)
                .ThenInclude(g => g.Nivel)
            .Include(c => c.Centro)
            .FirstOrDefaultAsync(c => c.IdCurso == idCurso);

        if (curso == null)
            return NotFound("Curso no encontrado.");

        if (!TieneAccesoAlCentro(curso.CentroId))
            return Forbid();

        var nivelCoordinador = NivelHelper.ObtenerNivelPorRol(User);
        if (nivelCoordinador != null && curso.Grado.Nivel.Nombre != nivelCoordinador)
            return Forbid();

        var periodo = await _context.PeriodosPublicacion
            .Include(p => p.AnioEscolar)
            .FirstOrDefaultAsync(p => p.IdPeriodoPublicacion == idPeriodoPublicacion);

        if (periodo == null)
            return NotFound("Período no encontrado.");

        var asignaciones = await _context.AsignacionesDocentes
            .Where(a =>
                a.IdCurso == idCurso &&
                a.IdAnioEscolar == periodo.IdAnioEscolar &&
                a.Activo &&
                !a.Materia.EsTecnica)
            .Select(a => new { a.IdAsignacionDocente, a.IdMateria, Materia = a.Materia.Nombre })
            .ToListAsync();

        var idsMaterias = asignaciones.Select(a => a.IdMateria).Distinct().ToList();

        var competenciasPorMateria = await _context.CompetenciasGradoMateria
            .Where(c =>
                c.IdGrado == curso.IdGrado &&
                idsMaterias.Contains(c.IdMateria) &&
                c.Competencia.Activa)
            .Select(c => new { c.IdMateria, c.IdCompetencia, c.Competencia.Codigo })
            .ToListAsync();

        var materias = asignaciones
            .GroupBy(a => new { a.IdMateria, a.Materia })
            .OrderBy(g => g.Key.Materia)
            .Select(g => new
            {
                idMateria = g.Key.IdMateria,
                nombre = g.Key.Materia,
                competencias = competenciasPorMateria
                    .Where(c => c.IdMateria == g.Key.IdMateria)
                    .GroupBy(c => c.IdCompetencia)
                    .Select(c => c.First())
                    .OrderBy(c => c.Codigo)
                    .Select(c => new { idCompetencia = c.IdCompetencia, codigo = c.Codigo })
                    .ToList()
            })
            .ToList();

        var estudiantes = await _context.Inscripciones
            .Where(i =>
                i.IdCurso == idCurso &&
                i.IdAnioEscolar == periodo.IdAnioEscolar &&
                i.Estado == "Activo")
            .Select(i => i.Estudiante)
            .Distinct()
            .OrderBy(e => e.Apellidos)
            .ThenBy(e => e.Nombres)
            .Select(e => new { e.IdEstudiante, e.Nombres, e.Apellidos })
            .ToListAsync();

        var idsAsignaciones = asignaciones.Select(a => a.IdAsignacionDocente).ToList();
        var materiaPorAsignacion = asignaciones.ToDictionary(a => a.IdAsignacionDocente, a => a.IdMateria);

        var calificaciones = await _context.CalificacionesCompetenciasPeriodo
            .Where(c =>
                idsAsignaciones.Contains(c.IdAsignacionDocente) &&
                c.IdPeriodoPublicacion == idPeriodoPublicacion &&
                c.Publicada)
            .ToListAsync();

        // (estudiante, materia, competencia) → nota final del período (nota + recuperación)
        var notasPorClave = calificaciones
            .GroupBy(c => (c.IdEstudiante, IdMateria: materiaPorAsignacion[c.IdAsignacionDocente], c.IdCompetencia))
            .ToDictionary(g => g.Key, g => (decimal?)Math.Round(g.First().NotaFinal, 2));

        var filas = estudiantes
            .Select((e, indice) => new
            {
                no = indice + 1,
                idEstudiante = e.IdEstudiante,
                nombreCompleto = e.Nombres + " " + e.Apellidos,
                notas = materias
                    .SelectMany(m => m.competencias.Select(c => new
                    {
                        idMateria = m.idMateria,
                        idCompetencia = c.idCompetencia,
                        valor = notasPorClave.TryGetValue((e.IdEstudiante, m.idMateria, c.idCompetencia), out var v)
                            ? v
                            : null
                    }))
                    .ToList()
            })
            .ToList();

        return Ok(new
        {
            centro = new { nombre = curso.Centro?.Nombre, codigo = curso.Centro?.Codigo },
            nivel = curso.Grado.Nivel.Nombre,
            grado = curso.Grado.Nombre,
            seccion = curso.Seccion,
            cursoNombre = curso.Nombre,
            anioEscolar = periodo.AnioEscolar.Nombre,
            periodo = new
            {
                id = periodo.IdPeriodoPublicacion,
                nombre = periodo.Nombre,
                fechaInicio = periodo.FechaInicio,
                fechaCierre = periodo.FechaCierre
            },
            materias,
            estudiantes = filas
        });
    }

    private bool TieneAccesoAlCentro(int centroId)
    {
        var rol = User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;

        if (rol == "Administrador")
            return true;

        var idCentroClaim = User.FindFirst("IdCentro")?.Value;

        if (!int.TryParse(idCentroClaim, out int idCentro))
            return false;

        return centroId == idCentro;
    }

}