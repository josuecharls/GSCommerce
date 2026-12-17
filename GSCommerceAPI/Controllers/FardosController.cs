using GSCommerce.Client.Models;
using GSCommerceAPI.Data;
using GSCommerceAPI.Helpers;
using GSCommerceAPI.Models;
using GSCommerceAPI.Models.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;

namespace GSCommerceAPI.Controllers;

[ApiController]
[Route("api/fardos")]
[Authorize]
public class FardosController : ControllerBase
{
    private const int IdUsuarioSistemas = 4033;
    private const int IdUsuarioFardosExtra = 4023;
    private readonly SyscharlesContext _context;

    public FardosController(SyscharlesContext context)
    {
        _context = context;
    }

    private int? UserId =>
        int.TryParse(User.FindFirst("userId")?.Value, out var id) ? id : null;

    private bool EsUsuarioAutorizado =>
        User.IsInRole("ALMACEN") || UserId == IdUsuarioFardosExtra || UserId == IdUsuarioSistemas;

    /// <summary>
    /// Normaliza código escaneado: quita sufijo de variante (051213-4 → 051213) y pad a 6.
    /// </summary>
    public static string NormalizarCodigoFardo(string? raw)
    {
        var s = (raw ?? string.Empty).Trim();
        if (s.Length == 0)
            return string.Empty;

        var sep = s.IndexOfAny(['-', '_', '/']);
        if (sep > 0)
            s = s[..sep].Trim();

        return CodigoArticuloUtil.Normalizar(s);
    }

    private static FardoDTO MapDto(Fardo f, bool conDetalles = false)
    {
        var dto = new FardoDTO
        {
            IdFardo = f.IdFardo,
            Nombre = f.Nombre,
            IdAlmacen = f.IdAlmacen,
            NombreAlmacen = f.IdAlmacenNavigation?.Nombre,
            Fecha = f.Fecha.ToDateTime(TimeOnly.MinValue),
            FechaRegistro = f.FechaRegistro,
            FechaConfirmacion = f.FechaConfirmacion,
            Estado = f.Estado,
            IdUsuario = f.IdUsuario,
            IdUsuarioConfirmacion = f.IdUsuarioConfirmacion,
            IdGuiaRemision = f.IdGuiaRemision,
            TotalUnidades = f.TotalUnidades
        };

        if (conDetalles && f.FardoDetalles != null)
        {
            dto.Detalles = f.FardoDetalles
                .OrderBy(d => d.IdArticulo)
                .Select(d => new FardoDetalleDTO
                {
                    IdFardoDetalle = d.IdFardoDetalle,
                    IdFardo = d.IdFardo,
                    IdArticulo = d.IdArticulo.Trim(),
                    Descripcion = d.Descripcion,
                    Cantidad = d.Cantidad
                }).ToList();
        }

        return dto;
    }

    private static List<FardoDetalle> ConstruirDetalles(IEnumerable<FardoDetalleDTO> detalles)
    {
        var agrupados = detalles
            .Where(d => !string.IsNullOrWhiteSpace(d.IdArticulo) && d.Cantidad > 0)
            .GroupBy(d => NormalizarCodigoFardo(d.IdArticulo))
            .Where(g => !string.IsNullOrEmpty(g.Key))
            .Select(g => new FardoDetalle
            {
                IdArticulo = g.Key,
                Descripcion = g.First().Descripcion?.Trim() ?? g.Key,
                Cantidad = g.Sum(x => x.Cantidad)
            })
            .ToList();

        return agrupados;
    }

    [HttpGet]
    public async Task<ActionResult<List<FardoDTO>>> Listar(
        [FromQuery] int idAlmacen,
        [FromQuery] DateTime fecha,
        CancellationToken ct = default)
    {
        if (!EsUsuarioAutorizado)
            return Forbid();

        if (idAlmacen <= 0)
            return BadRequest(new { mensaje = "Debe indicar el almacén" });

        var fechaOnly = DateOnly.FromDateTime(fecha.Date);

        var lista = await _context.Fardos
            .AsNoTracking()
            .Include(f => f.IdAlmacenNavigation)
            .Include(f => f.FardoDetalles)
            .Where(f => f.IdAlmacen == idAlmacen && f.Fecha == fechaOnly)
            .OrderBy(f => f.Nombre)
            .ToListAsync(ct);

        return Ok(lista.Select(f => MapDto(f, conDetalles: true)).ToList());
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<FardoDTO>> Obtener(int id, CancellationToken ct = default)
    {
        if (!EsUsuarioAutorizado)
            return Forbid();

        var fardo = await _context.Fardos
            .AsNoTracking()
            .Include(f => f.IdAlmacenNavigation)
            .Include(f => f.FardoDetalles)
            .FirstOrDefaultAsync(f => f.IdFardo == id, ct);

        if (fardo == null)
            return NotFound(new { mensaje = "Fardo no encontrado" });

        return Ok(MapDto(fardo, conDetalles: true));
    }

    [HttpGet("resolver-codigo/{codigo}")]
    public async Task<ActionResult<object>> ResolverCodigo(string codigo, CancellationToken ct = default)
    {
        if (!EsUsuarioAutorizado)
            return Forbid();

        var norm = NormalizarCodigoFardo(codigo);
        if (string.IsNullOrEmpty(norm))
            return BadRequest(new { mensaje = "Código vacío" });

        var articulo = await _context.Articulos
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.IdArticulo == norm && a.Estado, ct);

        if (articulo == null)
            return NotFound(new { mensaje = $"Código {norm} no existe en el maestro de artículos" });

        return Ok(new
        {
            idArticulo = articulo.IdArticulo.Trim(),
            descripcion = articulo.Descripcion,
            codigoLeido = codigo,
            codigoNormalizado = articulo.IdArticulo.Trim()
        });
    }

    [HttpPost]
    public async Task<ActionResult<FardoDTO>> Crear([FromBody] FardoGuardarRequest req, CancellationToken ct = default)
    {
        if (!EsUsuarioAutorizado)
            return Forbid();

        if (req.IdAlmacen <= 0)
            return BadRequest(new { mensaje = "Debe indicar el almacén" });

        var userId = UserId;
        if (!userId.HasValue)
            return Unauthorized();

        var detalles = ConstruirDetalles(req.Detalles);
        if (detalles.Count == 0)
            return BadRequest(new { mensaje = "El fardo debe tener al menos un artículo" });

        // Validar artículos existentes
        var codigos = detalles.Select(d => d.IdArticulo).ToList();
        var existentes = await _context.Articulos
            .AsNoTracking()
            .Where(a => codigos.Contains(a.IdArticulo))
            .Select(a => a.IdArticulo)
            .ToListAsync(ct);

        var faltantes = codigos.Except(existentes).ToList();
        if (faltantes.Count > 0)
            return BadRequest(new { mensaje = $"Artículos no encontrados: {string.Join(", ", faltantes)}" });

        // Completar descripciones desde maestro si vienen vacías
        var maestros = await _context.Articulos
            .AsNoTracking()
            .Where(a => codigos.Contains(a.IdArticulo))
            .ToDictionaryAsync(a => a.IdArticulo, a => a.Descripcion, ct);

        foreach (var d in detalles)
        {
            if (string.IsNullOrWhiteSpace(d.Descripcion) || d.Descripcion == d.IdArticulo)
                d.Descripcion = maestros.GetValueOrDefault(d.IdArticulo) ?? d.IdArticulo;
            if (d.Descripcion.Length > 200)
                d.Descripcion = d.Descripcion[..200];
        }

        var fechaOnly = DateOnly.FromDateTime(req.Fecha.Date);

        // Usar el máximo numérico existente (no Count) para no reutilizar nombres tras eliminar.
        var nombres = await _context.Fardos
            .Where(f => f.IdAlmacen == req.IdAlmacen && f.Fecha == fechaOnly)
            .Select(f => f.Nombre)
            .ToListAsync(ct);

        var maxNum = 0;
        foreach (var nombre in nombres)
        {
            if (nombre.Length > 2 &&
                nombre.StartsWith("F-", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(nombre.AsSpan(2), out var n) &&
                n > maxNum)
            {
                maxNum = n;
            }
        }

        var correlativo = maxNum + 1;

        var fardo = new Fardo
        {
            Nombre = $"F-{correlativo:D3}",
            IdAlmacen = req.IdAlmacen,
            Fecha = fechaOnly,
            FechaRegistro = DateTime.Now,
            Estado = "R",
            IdUsuario = userId.Value,
            TotalUnidades = detalles.Sum(d => d.Cantidad),
            FardoDetalles = detalles
        };

        _context.Fardos.Add(fardo);
        await _context.SaveChangesAsync(ct);

        await _context.Entry(fardo).Reference(f => f.IdAlmacenNavigation).LoadAsync(ct);

        return Ok(MapDto(fardo, conDetalles: true));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<FardoDTO>> Actualizar(int id, [FromBody] FardoActualizarRequest req, CancellationToken ct = default)
    {
        if (!EsUsuarioAutorizado)
            return Forbid();

        var fardo = await _context.Fardos
            .Include(f => f.FardoDetalles)
            .Include(f => f.IdAlmacenNavigation)
            .FirstOrDefaultAsync(f => f.IdFardo == id, ct);

        if (fardo == null)
            return NotFound(new { mensaje = "Fardo no encontrado" });

        if (fardo.Estado != "R")
            return BadRequest(new { mensaje = "El fardo ya está confirmado y no se puede editar" });

        var detalles = ConstruirDetalles(req.Detalles);
        if (detalles.Count == 0)
            return BadRequest(new { mensaje = "El fardo debe tener al menos un artículo" });

        var codigos = detalles.Select(d => d.IdArticulo).ToList();
        var maestros = await _context.Articulos
            .AsNoTracking()
            .Where(a => codigos.Contains(a.IdArticulo))
            .ToDictionaryAsync(a => a.IdArticulo, a => a.Descripcion, ct);

        if (maestros.Count != codigos.Count)
        {
            var faltantes = codigos.Except(maestros.Keys).ToList();
            return BadRequest(new { mensaje = $"Artículos no encontrados: {string.Join(", ", faltantes)}" });
        }

        _context.FardoDetalles.RemoveRange(fardo.FardoDetalles);
        fardo.FardoDetalles.Clear();

        foreach (var d in detalles)
        {
            d.Descripcion = string.IsNullOrWhiteSpace(d.Descripcion)
                ? maestros[d.IdArticulo]
                : d.Descripcion;
            if (d.Descripcion.Length > 200)
                d.Descripcion = d.Descripcion[..200];
            fardo.FardoDetalles.Add(d);
        }

        fardo.TotalUnidades = detalles.Sum(d => d.Cantidad);
        await _context.SaveChangesAsync(ct);

        return Ok(MapDto(fardo, conDetalles: true));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Eliminar(int id, CancellationToken ct = default)
    {
        if (!EsUsuarioAutorizado)
            return Forbid();

        var fardo = await _context.Fardos.FirstOrDefaultAsync(f => f.IdFardo == id, ct);
        if (fardo == null)
            return NotFound(new { mensaje = "Fardo no encontrado" });

        if (fardo.Estado != "R")
            return BadRequest(new { mensaje = "No se puede eliminar un fardo confirmado" });

        _context.Fardos.Remove(fardo);
        await _context.SaveChangesAsync(ct);
        return Ok(new { mensaje = "Fardo eliminado" });
    }

    [HttpPost("confirmar")]
    public async Task<IActionResult> Confirmar([FromBody] FardoConfirmarRequest req, CancellationToken ct = default)
    {
        if (!EsUsuarioAutorizado)
            return Forbid();

        if (req.IdAlmacen <= 0)
            return BadRequest(new { mensaje = "Debe indicar el almacén" });

        var userId = UserId;
        if (!userId.HasValue)
            return Unauthorized();

        var fechaOnly = DateOnly.FromDateTime(req.Fecha.Date);

        var fardos = await _context.Fardos
            .Where(f => f.IdAlmacen == req.IdAlmacen && f.Fecha == fechaOnly && f.Estado == "R")
            .ToListAsync(ct);

        if (fardos.Count == 0)
            return BadRequest(new { mensaje = "No hay fardos pendientes de confirmar para ese día/almacén" });

        var ahora = DateTime.Now;
        foreach (var f in fardos)
        {
            f.Estado = "C";
            f.FechaConfirmacion = ahora;
            f.IdUsuarioConfirmacion = userId.Value;
        }

        await _context.SaveChangesAsync(ct);
        return Ok(new { mensaje = $"{fardos.Count} fardo(s) confirmado(s)", cantidad = fardos.Count });
    }

    [HttpGet("consolidado")]
    public async Task<ActionResult<FardoConsolidadoDTO>> Consolidado(
        [FromQuery] int idAlmacen,
        [FromQuery] DateTime fecha,
        CancellationToken ct = default)
    {
        if (!EsUsuarioAutorizado)
            return Forbid();

        if (idAlmacen <= 0)
            return BadRequest(new { mensaje = "Debe indicar el almacén" });

        var fechaOnly = DateOnly.FromDateTime(fecha.Date);

        var almacen = await _context.Almacens.AsNoTracking()
            .FirstOrDefaultAsync(a => a.IdAlmacen == idAlmacen, ct);
        if (almacen == null)
            return NotFound(new { mensaje = "Almacén no encontrado" });

        var fardos = await _context.Fardos
            .AsNoTracking()
            .Include(f => f.FardoDetalles)
            .Where(f => f.IdAlmacen == idAlmacen && f.Fecha == fechaOnly && f.Estado == "C")
            .ToListAsync(ct);

        if (fardos.Count == 0)
            return BadRequest(new { mensaje = "No hay fardos confirmados para consolidar" });

        var items = fardos
            .SelectMany(f => f.FardoDetalles)
            .GroupBy(d => d.IdArticulo.Trim())
            .Select(g => new FardoConsolidadoItemDTO
            {
                IdArticulo = g.Key,
                Descripcion = g.First().Descripcion,
                Cantidad = g.Sum(x => x.Cantidad)
            })
            .OrderBy(x => x.IdArticulo)
            .ToList();

        var serie = await _context.SerieGuiaRemisions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.IdAlmacen == idAlmacen && s.Estado, ct);

        return Ok(new FardoConsolidadoDTO
        {
            IdAlmacen = idAlmacen,
            NombreAlmacen = almacen.Nombre,
            Fecha = fecha.Date,
            RucRemitente = almacen.Ruc,
            RazonSocialRemitente = almacen.RazonSocial,
            DireccionRemitente = almacen.Direccion,
            UbigeoRemitente = almacen.Ubigeo,
            SerieGuia = serie?.Serie,
            Items = items
        });
    }

    [HttpGet("pdf")]
    public async Task<IActionResult> GenerarPdf(
        [FromQuery] int idAlmacen,
        [FromQuery] DateTime fecha,
        CancellationToken ct = default)
    {
        if (!EsUsuarioAutorizado)
            return Forbid();

        if (idAlmacen <= 0)
            return BadRequest(new { mensaje = "Debe indicar el almacén" });

        var fechaOnly = DateOnly.FromDateTime(fecha.Date);

        var almacen = await _context.Almacens.AsNoTracking()
            .FirstOrDefaultAsync(a => a.IdAlmacen == idAlmacen, ct);
        if (almacen == null)
            return NotFound(new { mensaje = "Almacén no encontrado" });

        var lista = await _context.Fardos
            .AsNoTracking()
            .Include(f => f.IdAlmacenNavigation)
            .Include(f => f.FardoDetalles)
            .Where(f => f.IdAlmacen == idAlmacen && f.Fecha == fechaOnly)
            .OrderBy(f => f.Nombre)
            .ToListAsync(ct);

        var dtos = lista.Select(f => MapDto(f, conDetalles: true)).ToList();
        var titulo = $"FARDOS DÍA {fechaOnly:dd/MM/yyyy} ALMACÉN {almacen.Nombre}";

        var document = new FardosDocument(titulo, dtos);
        var pdf = document.GeneratePdf();
        var fileName = $"Fardos_{almacen.Nombre}_{fechaOnly:yyyyMMdd}.pdf";

        return File(pdf, "application/pdf", fileName);
    }
}
