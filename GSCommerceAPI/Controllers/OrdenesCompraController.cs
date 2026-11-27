using GSCommerce.Client.Models;
using GSCommerceAPI.Data;
using GSCommerceAPI.Helpers;
using GSCommerceAPI.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Linq;

namespace GSCommerceAPI.Controllers
{
    [ApiController]
    [Route("api/ordenes-compra")]
    public class OrdenesCompraController : ControllerBase
    {
        private readonly SyscharlesContext _context;

        public OrdenesCompraController(SyscharlesContext context)
        {
            _context = context;
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetOrdenCompra(int id)
        {
            var orden = await _context.OrdenDeCompraCabeceras
                .Include(o => o.OrdenDeCompraDetalles)
                .FirstOrDefaultAsync(o => o.IdOc == id);

            if (orden == null)
                return NotFound();

            return Ok(new OrdenCompraDTO
            {
                IdOc = orden.IdOc,
                IdProveedor = orden.IdProveedor,
                NumeroOc = orden.NumeroOc,
                FechaOc = orden.FechaOc,
                RucProveedor = orden.Rucproveedor,
                NombreProveedor = orden.NombreProveedor,
                DireccionProveedor = orden.DireccionProveedor,
                Moneda = orden.Moneda,
                TipoCambio = orden.TipoCambio,
                FormaPago = orden.FormaPago,
                SinIgv = orden.SinIgv,
                FechaEntrega = orden.FechaEntrega,
                Atencion = orden.Atencion,
                Glosa = orden.Glosa,
                ImporteSubTotal = orden.ImporteSubTotal,
                ImporteIgv = orden.ImporteIgv,
                ImporteTotal = orden.ImporteTotal,
                EstadoEmision = orden.EstadoEmision,
                EstadoAtencion = orden.EstadoAtencion,
                Detalles = orden.OrdenDeCompraDetalles
                    .OrderBy(d => d.Item)
                    .Select(d => new OrdenCompraDetalleDTO
                    {
                        IdOc = d.IdOc,
                        Item = d.Item,
                        IdArticulo = d.IdArticulo,
                        DescripcionArticulo = d.DescripcionArticulo,
                        UnidadMedida = d.UnidadMedida,
                        Cantidad = d.Cantidad,
                        CostoUnitario = d.CostoUnitario,
                        Total = d.Total
                    }).ToList()
            });
        }

        [HttpGet("list")]
        public async Task<IActionResult> List(DateTime desde, DateTime hasta, int? idProveedor = null, string? searchItem = null)
        {
            var inicio = desde.Date;
            var finExclusivo = hasta.Date.AddDays(1);
            var st = searchItem?.Trim();

            var query = _context.VListadoOc1s
                .Where(o => o.FechaOc >= inicio && o.FechaOc < finExclusivo);
            if (idProveedor.HasValue && idProveedor.Value > 0)
                query = query.Where(o => o.IdProveedor == idProveedor.Value);

            if (!string.IsNullOrWhiteSpace(st))
            {
                var ocIdsWithItem = _context.OrdenDeCompraDetalles
                    .Where(d => EF.Functions.Like(d.IdArticulo, $"%{st}%") || EF.Functions.Like(d.DescripcionArticulo, $"%{st}%"))
                    .Select(d => d.IdOc)
                    .Distinct();
                query = query.Where(o => ocIdsWithItem.Contains(o.IdOc));
            }

            var lista = await query
                .OrderByDescending(o => o.FechaOc)
                .Select(o => new OrdenCompraConsultaDTO
                {
                    IdOc = o.IdOc,
                    IdProveedor = o.IdProveedor,
                    Nombre = o.Nombre,
                    NumeroOc = o.NumeroOc,
                    FechaOc = o.FechaOc,
                    FechaEntrega = o.FechaEntrega,
                    ImporteSubTotal = o.ImporteSubTotal,
                    ImporteIgv = o.ImporteIgv,
                    ImporteTotal = o.ImporteTotal,
                    Estado = o.Estado,
                    FechaAtencionTotal = o.FechaAtencionTotal,
                    FechaAnulado = o.FechaAnulado,
                    Glosa = o.Glosa
                })
                .ToListAsync();

            // Los pagos PP- se listan desde Ingresos/Egresos (NumeroOC es char(7) y no cabe PP-{id} actuales).
            lista = lista
                .Where(o => !EsPagoProveedor(o.NumeroOc))
                .ToList();

            var idsOc = lista.Select(l => l.IdOc).ToList();
            if (idsOc.Any())
            {
                var estados = await _context.OrdenDeCompraCabeceras
                    .Where(o => idsOc.Contains(o.IdOc))
                    .Select(o => new { o.IdOc, o.EstadoAtencion })
                    .ToDictionaryAsync(o => o.IdOc, o => o.EstadoAtencion);

                foreach (var item in lista)
                {
                    if (estados.TryGetValue(item.IdOc, out var estadoAtencion) &&
                        !string.IsNullOrEmpty(estadoAtencion))
                    {
                        var estadoNormalizado = estadoAtencion.Trim();
                        if (estadoNormalizado.Equals("IN", StringComparison.OrdinalIgnoreCase))
                        {
                            item.Estado = "INGRESADO";
                        }
                        else if (estadoNormalizado.Equals("AN", StringComparison.OrdinalIgnoreCase))
                        {
                            item.Estado = "ANULADO";
                        }
                    }
                }
            }

            var pagosQuery = _context.IngresosEgresosCabeceras
                .AsNoTracking()
                .Where(i => i.Naturaleza == "E"
                    && i.Tipo == "PAGO PROVEEDORES"
                    && i.Fecha >= inicio
                    && i.Fecha < finExclusivo);

            if (idProveedor.HasValue && idProveedor.Value > 0)
                pagosQuery = pagosQuery.Where(i => i.IdProveedor == idProveedor.Value);

            var pagosRaw = await pagosQuery
                .Select(i => new
                {
                    i.IdIngresoEgreso,
                    i.IdProveedor,
                    i.Fecha,
                    i.Glosa,
                    i.Monto,
                    i.Estado,
                    Almacen = i.IdAlmacenNavigation.Nombre
                })
                .ToListAsync();

            if (pagosRaw.Count > 0)
            {
                var provIds = pagosRaw
                    .Where(p => p.IdProveedor.HasValue && p.IdProveedor.Value > 0)
                    .Select(p => p.IdProveedor!.Value)
                    .Distinct()
                    .ToList();

                var proveedores = provIds.Count == 0
                    ? new Dictionary<int, string>()
                    : await _context.Proveedors
                        .AsNoTracking()
                        .Where(p => provIds.Contains(p.IdProveedor))
                        .ToDictionaryAsync(p => p.IdProveedor, p => p.Nombre);

                // OC espejo solo existe cuando PP-{id} cabe en char(7).
                var numerosEspejo = pagosRaw
                    .Select(p => $"PP-{p.IdIngresoEgreso}")
                    .Where(n => n.Length <= 7)
                    .ToList();

                var ocPorNumero = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                if (numerosEspejo.Count > 0)
                {
                    var ocEspejo = await _context.OrdenDeCompraCabeceras
                        .AsNoTracking()
                        .Where(o => EF.Functions.Like(o.NumeroOc, "PP-%"))
                        .Select(o => new { o.IdOc, o.NumeroOc })
                        .ToListAsync();

                    foreach (var oc in ocEspejo)
                    {
                        var key = oc.NumeroOc.Trim();
                        if (numerosEspejo.Contains(key, StringComparer.OrdinalIgnoreCase) && !ocPorNumero.ContainsKey(key))
                            ocPorNumero[key] = oc.IdOc;
                    }
                }

                foreach (var p in pagosRaw)
                {
                    var nombreProveedor = p.IdProveedor.HasValue && proveedores.TryGetValue(p.IdProveedor.Value, out var nom)
                        ? nom
                        : string.Empty;

                    if (!string.IsNullOrWhiteSpace(st))
                    {
                        var matchGlosa = !string.IsNullOrEmpty(p.Glosa) &&
                            p.Glosa.Contains(st, StringComparison.OrdinalIgnoreCase);
                        var matchProveedor = !string.IsNullOrEmpty(nombreProveedor) &&
                            nombreProveedor.Contains(st, StringComparison.OrdinalIgnoreCase);
                        var matchNumero = $"PP-{p.IdIngresoEgreso}".Contains(st, StringComparison.OrdinalIgnoreCase);
                        if (!matchGlosa && !matchProveedor && !matchNumero)
                            continue;
                    }

                    var numeroOc = $"PP-{p.IdIngresoEgreso}";
                    ocPorNumero.TryGetValue(numeroOc, out var idOc);

                    lista.Add(new OrdenCompraConsultaDTO
                    {
                        IdOc = idOc,
                        IdProveedor = p.IdProveedor ?? 0,
                        Nombre = nombreProveedor,
                        NumeroOc = numeroOc,
                        FechaOc = p.Fecha,
                        FechaEntrega = p.Fecha,
                        ImporteSubTotal = p.Monto,
                        ImporteIgv = 0m,
                        ImporteTotal = p.Monto,
                        Estado = p.Estado == "A" ? "ANULADO" : "REGISTRADO",
                        Almacen = p.Almacen,
                        Glosa = p.Glosa ?? string.Empty
                    });
                }
            }

            lista = lista
                .OrderByDescending(o => o.FechaOc)
                .ToList();

            return Ok(lista);
        }

        private static bool EsPagoProveedor(string? numeroOc)
        {
            if (string.IsNullOrWhiteSpace(numeroOc))
                return false;

            return numeroOc.TrimStart().StartsWith("PP-", StringComparison.OrdinalIgnoreCase);
        }


        [HttpPost]
        public async Task<IActionResult> Crear([FromBody] OrdenCompraDTO dto)
        {
            if (dto == null || dto.Detalles == null || !dto.Detalles.Any())
                return BadRequest("Datos incompletos.");

            using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var cabecera = new OrdenDeCompraCabecera
                {
                    IdProveedor = dto.IdProveedor,
                    NumeroOc = dto.NumeroOc,
                    FechaOc = dto.FechaOc,
                    Rucproveedor = dto.RucProveedor,
                    NombreProveedor = dto.NombreProveedor,
                    DireccionProveedor = dto.DireccionProveedor,
                    Moneda = dto.Moneda,
                    TipoCambio = dto.TipoCambio,
                    FormaPago = dto.FormaPago,
                    SinIgv = dto.SinIgv,
                    FechaEntrega = dto.FechaEntrega,
                    Atencion = dto.Atencion,
                    Glosa = dto.Glosa,
                    ImporteSubTotal = dto.ImporteSubTotal,
                    ImporteIgv = dto.ImporteIgv,
                    ImporteTotal = dto.ImporteTotal,
                    EstadoEmision = false,
                    EstadoAtencion = "PE",
                    FechaRegistra = DateTime.Now
                };

                _context.OrdenDeCompraCabeceras.Add(cabecera);
                await _context.SaveChangesAsync();

                int item = 1;
                foreach (var d in dto.Detalles)
                {
                    var detalle = new OrdenDeCompraDetalle
                    {
                        IdOc = cabecera.IdOc,
                        Item = item++,
                        IdArticulo = d.IdArticulo,
                        DescripcionArticulo = d.DescripcionArticulo,
                        UnidadMedida = d.UnidadMedida,
                        Cantidad = d.Cantidad,
                        CostoUnitario = d.CostoUnitario,
                        Total = d.Total
                    };
                    _context.OrdenDeCompraDetalles.Add(detalle);
                }

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                dto.IdOc = cabecera.IdOc;
                return Ok(dto);
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, $"Error al registrar OC: {ex.Message}");
            }
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> Actualizar(int id, [FromBody] OrdenCompraDTO dto)
        {
            if (dto == null || dto.Detalles == null || !dto.Detalles.Any())
                return BadRequest("Datos incompletos.");

            var orden = await _context.OrdenDeCompraCabeceras
                .Include(o => o.OrdenDeCompraDetalles)
                .FirstOrDefaultAsync(o => o.IdOc == id);

            if (orden == null)
                return NotFound();

            if (!string.Equals(orden.EstadoAtencion, "PE", StringComparison.OrdinalIgnoreCase))
                return BadRequest("Solo las órdenes pendientes pueden editarse.");

            using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                orden.IdProveedor = dto.IdProveedor;
                orden.NumeroOc = dto.NumeroOc;
                orden.FechaOc = dto.FechaOc;
                orden.Rucproveedor = dto.RucProveedor;
                orden.NombreProveedor = dto.NombreProveedor;
                orden.DireccionProveedor = dto.DireccionProveedor;
                orden.Moneda = dto.Moneda;
                orden.TipoCambio = dto.TipoCambio;
                orden.FormaPago = dto.FormaPago;
                orden.SinIgv = dto.SinIgv;
                orden.FechaEntrega = dto.FechaEntrega;
                orden.Atencion = dto.Atencion;
                orden.Glosa = dto.Glosa;
                orden.ImporteSubTotal = dto.ImporteSubTotal;
                orden.ImporteIgv = dto.ImporteIgv;
                orden.ImporteTotal = dto.ImporteTotal;

                _context.OrdenDeCompraDetalles.RemoveRange(orden.OrdenDeCompraDetalles);

                int item = 1;
                foreach (var d in dto.Detalles)
                {
                    var detalle = new OrdenDeCompraDetalle
                    {
                        IdOc = orden.IdOc,
                        Item = item++,
                        IdArticulo = d.IdArticulo,
                        DescripcionArticulo = d.DescripcionArticulo,
                        UnidadMedida = d.UnidadMedida,
                        Cantidad = d.Cantidad,
                        CostoUnitario = d.CostoUnitario,
                        Total = d.Total
                    };
                    _context.OrdenDeCompraDetalles.Add(detalle);
                }

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                return NoContent();
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, $"Error al actualizar OC: {ex.Message}");
            }
        }

        [HttpPost("{id}/generar-ingreso")]
        public async Task<IActionResult> GenerarIngreso(int id, int idAlmacen)
        {
            if (idAlmacen != 1009)
                return BadRequest("El ingreso por orden de compra debe registrarse en el Almacen Principal.");

            var orden = await _context.OrdenDeCompraCabeceras
                .Include(o => o.OrdenDeCompraDetalles)
                .FirstOrDefaultAsync(o => o.IdOc == id);
            if (orden == null) return NotFound();
            if (!string.Equals(orden.EstadoAtencion, "PE", StringComparison.OrdinalIgnoreCase))
                return BadRequest("La orden ya fue ingresada o no está pendiente.");

            using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var mov = new MovimientosCabecera
                {
                    IdAlmacen = idAlmacen,
                    Tipo = "I",
                    Motivo = "OC",
                    Fecha = DateOnly.FromDateTime(DateTime.Now),
                    Descripcion = orden.Glosa,
                    IdProveedor = orden.IdProveedor,
                    IdOc = orden.IdOc,
                    IdUsuario = orden.IdUsuarioRegistra ?? 0,
                    FechaHoraRegistro = DateTime.Now,
                    Estado = "E"
                };
                _context.MovimientosCabeceras.Add(mov);
                await _context.SaveChangesAsync();

                int item = 1;
                foreach (var d in orden.OrdenDeCompraDetalles)
                {
                    var det = new MovimientosDetalle
                    {
                        IdMovimiento = mov.IdMovimiento,
                        Item = item++,
                        IdArticulo = d.IdArticulo,
                        IdVariante = IdVarianteUtil.Normalizar(d.IdVariante),
                        DescripcionArticulo = d.DescripcionArticulo,
                        Cantidad = d.Cantidad,
                        Valor = d.CostoUnitario
                    };
                    _context.MovimientosDetalles.Add(det);
                }

                await _context.SaveChangesAsync();

                // Aumentar stock y registrar en kardex por cada detalle
                foreach (var d in orden.OrdenDeCompraDetalles)
                {
                    var nv = IdVarianteUtil.Normalizar(d.IdVariante);
                    var stock = await IdVarianteUtil.BuscarStockAlmacenAsync(
                        _context.StockAlmacens, idAlmacen, d.IdArticulo);

                    var saldoInicial = stock?.Stock ?? 0;
                    if (stock == null)
                    {
                        stock = new StockAlmacen
                        {
                            IdAlmacen = idAlmacen,
                            IdArticulo = d.IdArticulo,
                            Stock = 0,
                            StockMinimo = 0
                        };
                        _context.StockAlmacens.Add(stock);
                    }

                    stock.Stock += d.Cantidad;
                    var saldoFinal = stock.Stock;

                    _context.Kardices.Add(new Kardex
                    {
                        IdAlmacen = idAlmacen,
                        IdArticulo = d.IdArticulo,
                        IdVariante = nv,
                        TipoMovimiento = "I",
                        Fecha = DateTime.Now,
                        SaldoInicial = saldoInicial,
                        Cantidad = d.Cantidad,
                        SaldoFinal = saldoFinal,
                        Valor = d.CostoUnitario,
                        Origen = orden.Glosa,
                        NoKardexGeneral = false
                    });
                }

                await _context.SaveChangesAsync();

                orden.EstadoAtencion = "IN";
                orden.FechaAtencionTotal = DateTime.Now;

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                return Ok(new { mov.IdMovimiento, Estado = "INGRESADO" });
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, $"Error al generar ingreso: {ex.Message}");
            }
        }

        [HttpPost("{id}/anular")]
        public async Task<IActionResult> Anular(int id)
        {
            var orden = await _context.OrdenDeCompraCabeceras
                .Include(o => o.OrdenDeCompraDetalles)
                .FirstOrDefaultAsync(o => o.IdOc == id);

            if (orden == null)
                return NotFound();

            var estadoActual = orden.EstadoAtencion?.Trim() ?? string.Empty;

            if (string.Equals(estadoActual, "AN", StringComparison.OrdinalIgnoreCase))
                return BadRequest("La orden ya fue anulada.");

            if (!string.Equals(estadoActual, "IN", StringComparison.OrdinalIgnoreCase))
                return BadRequest("Solo se pueden anular órdenes ingresadas.");

            var movimientos = await _context.MovimientosCabeceras
                .Include(m => m.MovimientosDetalles)
                .Where(m => m.IdOc == id)
                .OrderByDescending(m => m.FechaHoraRegistro)
                .ToListAsync();

            if (!movimientos.Any())
                return BadRequest("No se encontró un movimiento de ingreso asociado a la orden.");

            var movimientoActivo = movimientos
                .FirstOrDefault(m => !string.Equals(m.Estado?.Trim(), "A", StringComparison.OrdinalIgnoreCase));

            if (movimientoActivo == null)
                return BadRequest("El movimiento de ingreso ya se encuentra anulado.");

            using var tx = await _context.Database.BeginTransactionAsync();

            try
            {
                var fecha = DateTime.Now;
                movimientoActivo.Estado = "A";

                foreach (var det in movimientoActivo.MovimientosDetalles)
                {
                    var stock = await IdVarianteUtil.BuscarStockAlmacenAsync(
                        _context.StockAlmacens, movimientoActivo.IdAlmacen, det.IdArticulo);

                    if (stock == null || stock.Stock < det.Cantidad)
                    {
                        await tx.RollbackAsync();
                        return BadRequest($"Stock insuficiente para el artículo {det.IdArticulo} en el almacén {movimientoActivo.IdAlmacen}.");
                    }

                    var saldoInicial = stock.Stock;
                    stock.Stock -= det.Cantidad;

                    _context.Kardices.Add(new Kardex
                    {
                        IdAlmacen = movimientoActivo.IdAlmacen,
                        IdArticulo = det.IdArticulo,
                        IdVariante = IdVarianteUtil.Normalizar(det.IdVariante),
                        TipoMovimiento = "E",
                        Fecha = fecha,
                        SaldoInicial = saldoInicial,
                        Cantidad = det.Cantidad,
                        SaldoFinal = stock.Stock,
                        Valor = det.Valor,
                        Origen = $"ANULACIÓN OC {orden.NumeroOc}",
                        NoKardexGeneral = false
                    });
                }

                orden.EstadoAtencion = "AN";
                orden.FechaAnulado = fecha;
                orden.FechaAtencionTotal = null;

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                return Ok(new { Estado = "ANULADO" });
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, $"Error al anular la orden: {ex.Message}");
            }
        }

    }
}