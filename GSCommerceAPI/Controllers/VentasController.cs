using ClosedXML.Excel;
using GSCommerce.Client.Models;
using GSCommerce.Client.Models.DTOs.Reportes;
using GSCommerce.Client.Models.SUNAT;
using GSCommerceAPI.Data;
using GSCommerceAPI.Helpers;
using GSCommerceAPI.Models;
using GSCommerceAPI.Services.Reportes;
using GSCommerceAPI.Models.Reportes; // For VentaDiariaAlmacenDTO
using GSCommerceAPI.Services.Caja;
using GSCommerceAPI.Models.SUNAT.DTOs;
using GSCommerceAPI.Services.SUNAT;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text;


namespace GSCommerceAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class VentasController : ControllerBase
    {
        private readonly SyscharlesContext _context;
        private readonly IFacturacionElectronicaService _facturacionService;
        private readonly ReporteAvanceHoraProvider _reporteAvanceHoraProvider;
        private readonly ICajaVentasDiariasService _cajaVentas;
        private const int IdAlmacenDistribucion = 1009;

        public VentasController(
            SyscharlesContext context,
            IFacturacionElectronicaService facturacionService,
            ReporteAvanceHoraProvider reporteAvanceHoraProvider,
            ICajaVentasDiariasService cajaVentas)
        {
            _context = context;
            _facturacionService = facturacionService;
            _reporteAvanceHoraProvider = reporteAvanceHoraProvider;
            _cajaVentas = cajaVentas;
        }

        [HttpGet("{id}")]
        [Authorize]
        public async Task<IActionResult> ObtenerVentaPorId(int id)
        {
            var cabecera = await _context.ComprobanteDeVentaCabeceras
                .Include(c => c.ComprobanteDeVentaDetalles)
                .Include(c => c.IdTipoDocumentoNavigation)
                .FirstOrDefaultAsync(c => c.IdComprobante == id);

            if (cabecera == null)
                return NotFound();

            var almacen = await _context.Almacens
                .Where(a => a.IdAlmacen == cabecera.IdAlmacen)
                .Select(a => new { a.Nombre, a.Ruc, a.RazonSocial, a.Direccion })
                .FirstOrDefaultAsync();

            var nombreCajero = await _context.Usuarios
                .Where(u => u.IdUsuario == cabecera.IdCajero)
                .Select(u => u.Nombre)
                .FirstOrDefaultAsync();

            var nombreVendedor = await _context.Personals
                .Where(p => p.IdPersonal == cabecera.IdVendedor)
                .Select(p => p.Nombres + " " + p.Apellidos)
                .FirstOrDefaultAsync();

            var pagos = await (from p in _context.VDetallePagoVenta1s
                               join tp in _context.TipoPagoVenta on p.IdTipoPagoVenta equals tp.IdTipoPagoVenta
                               where p.IdComprobante == id
                               select new DetallePagoDTO
                               {
                                   IdDetallePagoVenta = p.IdDetallePagoVenta,
                                   IdComprobante = p.IdComprobante,
                                   IdTipoPagoVenta = p.IdTipoPagoVenta,
                                   Soles = p.Soles,
                                   Dolares = p.Dolares,
                                   Datos = p.Datos,
                                   CodigoVerificacion = p.Datos,
                                   Vuelto = p.Vuelto,
                                   PorcentajeTarjetaSoles = p.PorcentajeTarjetaSoles,
                                   PorcentajeTarjetaDolares = p.PorcentajeTarjetaDolares,
                                   FormaPago = tp.Descripcion,
                                   Monto = p.Soles > 0 ? p.Soles : p.Dolares,
                                   Tipo = tp.Tipo
                               }).ToListAsync();

            // Obtener estado SUNAT del comprobante (solo fila de venta, no NC)
            var estadoSunat = await _context.Comprobantes
                .Where(c => c.IdComprobante == id && !c.EsNota)
                .Select(c => new { c.EnviadoSunat, c.Estado, c.RespuestaSunat })
                .FirstOrDefaultAsync();

            string estadoSunatDescripcion = "PENDIENTE";
            if (estadoSunat != null)
            {
                if (estadoSunat.EnviadoSunat.HasValue && estadoSunat.EnviadoSunat.Value)
                    estadoSunatDescripcion = estadoSunat.Estado ? "ACEPTADO" : "RECHAZADO";
                else if (!string.IsNullOrWhiteSpace(estadoSunat.RespuestaSunat))
                    estadoSunatDescripcion = "RECHAZADO";
            }

            var venta = new VentaDTO
            {
                IdTipoDocumento = cabecera.IdTipoDocumento,
                TipoDocumento = cabecera.IdTipoDocumentoNavigation?.Abreviatura ?? "",
                Serie = cabecera.Serie,
                Numero = cabecera.Numero,
                Fecha = cabecera.Fecha,
                IdCliente = cabecera.IdCliente,
                Dniruc = cabecera.Dniruc,
                Nombre = cabecera.Nombre,
                Direccion = cabecera.Direccion,
                TipoCambio = cabecera.TipoCambio,
                SubTotal = cabecera.SubTotal,
                Igv = cabecera.Igv,
                Total = cabecera.Total,
                Redondeo = cabecera.Redondeo,
                Apagar = cabecera.Apagar,
                AFavor = cabecera.Total,
                IdVendedor = cabecera.IdVendedor,
                IdCajero = cabecera.IdCajero,
                IdAlmacen = cabecera.IdAlmacen,
                Detalles = cabecera.ComprobanteDeVentaDetalles.Select(d => new VentaDetalleDTO
                {
                    Item = d.Item,
                    CodigoItem = d.IdArticulo,
                    DescripcionItem = d.Descripcion,
                    UnidadMedida = d.UnidadMedida,
                    Cantidad = d.Cantidad,
                    PrecioUnitario = d.Precio,
                    PorcentajeDescuento = d.PorcentajeDescuento,
                    Total = d.Total,
                    IdVariante = d.IdVariante
                }).ToList(),
                RucEmisor = almacen?.Ruc,
                RazonSocialEmisor = almacen?.RazonSocial ?? almacen?.Nombre,
                DireccionEmisor = almacen?.Direccion,
                NombreCajero = nombreCajero,
                NombreVendedor = nombreVendedor,
                Pagos = pagos,
                Vuelto = pagos.FirstOrDefault(p => p.Vuelto.HasValue)?.Vuelto ?? 0m,
                EstadoSunat = estadoSunatDescripcion
            };

            return Ok(venta);
        }

        public class ActualizarVendedorRequest
        {
            public int IdVendedor { get; set; }
        }

        /// <summary>
        /// Corrige el IdVendedor de un comprobante. Exclusivo para sistemas (IdUsuario = 4033).
        /// </summary>
        [HttpPut("{id:int}/vendedor")]
        [Authorize]
        public async Task<IActionResult> ActualizarVendedor(int id, [FromBody] ActualizarVendedorRequest? body)
        {
            var userIdClaim = User.FindFirst("userId")?.Value;
            if (!int.TryParse(userIdClaim, out var userId) || userId != 4033)
                return Forbid();

            if (body == null || body.IdVendedor <= 0)
                return BadRequest("IdVendedor inválido.");

            var cabecera = await _context.ComprobanteDeVentaCabeceras
                .FirstOrDefaultAsync(c => c.IdComprobante == id);

            if (cabecera == null)
                return NotFound("Comprobante no encontrado.");

            var vendedor = await _context.Personals
                .FirstOrDefaultAsync(p =>
                    p.IdPersonal == body.IdVendedor
                    && p.Cargo == "VENDEDOR"
                    && p.Estado
                    && p.IdAlmacen == cabecera.IdAlmacen);

            if (vendedor == null)
                return BadRequest("El vendedor no es válido, no está activo o no pertenece al almacén del comprobante.");

            cabecera.IdVendedor = body.IdVendedor;
            await _context.SaveChangesAsync();

            var nombreVendedor = $"{vendedor.Nombres} {vendedor.Apellidos}".Trim();

            return Ok(new
            {
                IdComprobante = id,
                IdVendedor = cabecera.IdVendedor,
                NombreVendedor = nombreVendedor
            });
        }

        [HttpGet("resumen-admin")]
        public async Task<IActionResult> ObtenerResumenAdmin([FromQuery] int? idAlmacen, [FromQuery] int? idUsuario)
        {
            var fechaHoy = DateOnly.FromDateTime(DateTime.Today);

            var resumen = new ResumenDiarioDTO();

            var pagosQuery =
                from c in _context.ComprobanteDeVentaCabeceras
                join p in _context.VDetallePagoVenta1s on c.IdComprobante equals p.IdComprobante
                where DateOnly.FromDateTime(c.Fecha) == fechaHoy
                      && !c.ExcluirDeEstadisticas
                      && (c.Estado != "A" || c.GeneroNc != null)
                      && (!idAlmacen.HasValue || c.IdAlmacen == idAlmacen)
                      && (!idUsuario.HasValue || c.IdCajero == idUsuario)
                select new { p.Descripcion, p.Soles, p.Vuelto };

            var pagos = await pagosQuery.ToListAsync();

            foreach (var p in pagos)
            {
                var descripcion = (p.Descripcion ?? string.Empty)
                    .Split(' ')[0]
                    .ToLowerInvariant();
                var monto = p.Soles;
                var vuelto = p.Vuelto ?? 0m;

                switch (descripcion)
                {
                    case "efectivo":
                        if (monto > 0)
                            resumen.Efectivo += monto - vuelto;
                        break;
                    case "tarjeta":
                    case "online":
                        if (monto > 0)
                            resumen.Tarjeta += monto;
                        break;
                    case "n.c":
                    case "n.c.":
                        if (monto > 0)
                            resumen.NotaCredito += monto;
                        break;
                }
            }

            var cierresQuery = _context.VCierreEnLinea1s
                .Where(c => c.Fecha == fechaHoy);
            if (idAlmacen.HasValue && idAlmacen > 0)
                cierresQuery = cierresQuery.Where(c => c.IdAlmacen == idAlmacen);
            if (idUsuario.HasValue && idUsuario > 0)
                cierresQuery = cierresQuery.Where(c => c.IdUsuario == idUsuario);
            var cierres = await cierresQuery.ToListAsync();


            foreach (var c in cierres)
            {
                switch (c.Categoria)
                {
                    case "Saldo Inicial": resumen.SaldoInicial = c.Monto ?? 0; break;
                    case "I": resumen.Ingresos = c.Monto ?? 0; break;
                    case "E": resumen.Egresos = c.Monto ?? 0; break;
                }
            }

            return Ok(resumen);
        }

        [HttpPut("anular-ticket/{id:int}")]
        [Authorize]
        public async Task<IActionResult> AnularTicket(int id, [FromBody] AnulacionTicketDTO dto)
        {
            var cargo = User.FindFirst("Cargo")?.Value ?? string.Empty;
            if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
                return Forbid();

            var cabecera = await _context.ComprobanteDeVentaCabeceras
                .Include(c => c.ComprobanteDeVentaDetalles)
                .FirstOrDefaultAsync(c => c.IdComprobante == id);

            if (cabecera == null)
                return NotFound();

            if (cabecera.IdTipoDocumento != 4)
                return BadRequest("Solo se pueden anular tickets.");

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                cabecera.Estado = "A";
                cabecera.IdUsuarioAnula = dto.IdUsuario;
                cabecera.FechaHoraUsuarioAnula = DateTime.Now;

                foreach (var det in cabecera.ComprobanteDeVentaDetalles)
                {
                    var nv = IdVarianteUtil.Normalizar(det.IdVariante);
                    var stock = await IdVarianteUtil.BuscarStockAlmacenAsync(
                        _context.StockAlmacens, cabecera.IdAlmacen, det.IdArticulo);

                    var saldoInicial = stock?.Stock ?? 0;

                    if (stock == null)
                    {
                        stock = new StockAlmacen
                        {
                            IdAlmacen = cabecera.IdAlmacen,
                            IdArticulo = det.IdArticulo,
                            Stock = 0,
                            StockMinimo = 0
                        };
                        _context.StockAlmacens.Add(stock);
                    }

                    stock.Stock += det.Cantidad;
                    var saldoFinal = stock.Stock;

                    var valor = det.Precio * (1 - det.PorcentajeDescuento);

                    _context.Kardices.Add(new Kardex
                    {
                        IdAlmacen = cabecera.IdAlmacen,
                        IdArticulo = det.IdArticulo,
                        IdVariante = nv,
                        TipoMovimiento = "I",
                        Fecha = DateTime.Now,
                        SaldoInicial = saldoInicial,
                        Cantidad = det.Cantidad,
                        SaldoFinal = saldoFinal,
                        Valor = valor,
                        Origen = $"ANULACIÓN Venta: {cabecera.Serie}-{cabecera.Numero}",
                        NoKardexGeneral = false
                    });
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                return NoContent();
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return StatusCode(500, $"Error al anular ticket: {ex.Message}");
            }
        }

        [HttpGet("reporte-total-tiendas")]
        public async Task<ActionResult<List<ReporteTotalTiendasDTO>>> GetReporteTotalTiendas(
            [FromQuery] DateTime desde,
            [FromQuery] DateTime hasta,
            [FromQuery] int? idAlmacen // ← filtro opcional
        )
        {
            var desdeDate = desde.Date;
            var hastaExcl = hasta.Date.AddDays(1);
            var almacenesActivos = await ObtenerIdsAlmacenesActivosAsync();

            var ventasQuery = _context.VCierreVentaDiaria1s
                .AsNoTracking()
                .Where(v => v.Fecha >= desdeDate && v.Fecha < hastaExcl)
                .Where(v => !idAlmacen.HasValue || v.IdAlmacen == idAlmacen.Value);

            ventasQuery = from v in ventasQuery
                          join c in _context.ComprobanteDeVentaCabeceras
                              on new { v.IdAlmacen, v.Serie, v.Numero, IdCajero = v.IdCajero, Total = v.Total }
                              equals new { c.IdAlmacen, c.Serie, c.Numero, IdCajero = c.IdCajero, Total = c.Total }
                          where c.Fecha >= v.Fecha.Date && c.Fecha < v.Fecha.Date.AddDays(1)
                                && !(c.Estado == "A" &&
                                     (string.IsNullOrEmpty(c.GeneroNc) || c.ExcluirDeEstadisticas) &&
                                     c.FechaHoraUsuarioAnula.HasValue &&
                                     c.FechaHoraUsuarioAnula.Value.Date == v.Fecha.Date)
                          select v;

            var ventas = CajaVentasDiariasService.DistinctVentasDiarias(await ventasQuery.ToListAsync())
                .Where(v => almacenesActivos.Contains(v.IdAlmacen))
                .ToList();

            var montos = ventas
                .GroupBy(v => v.IdAlmacen)
                .Select(g =>
                {
                    decimal vEfectivo = 0m, vTarjeta = 0m;
                    foreach (var v in g)
                    {
                        var tipo = v.Descripcion.Split(' ')[0];
                        switch (tipo)
                        {
                            case "Efectivo":
                                vEfectivo += v.Soles - (v.Vuelto ?? 0m);
                                break;
                            case "Tarjeta":
                            case "Online":
                                vTarjeta += v.Soles;
                                break;
                        }
                    }
                    return new { IdAlmacen = g.Key, Venta = vEfectivo + vTarjeta };
                })
                .ToList();

            var totalGlobal = montos.Sum(x => x.Venta);
            var ids = montos.Select(x => x.IdAlmacen).ToList();

            var nombres = await _context.Almacens
                .Where(a => ids.Contains(a.IdAlmacen))
                .Select(a => new { a.IdAlmacen, a.Nombre })
                .ToListAsync();

            var resultado = montos
                .Select(x =>
                {
                    var nombre = nombres.FirstOrDefault(n => n.IdAlmacen == x.IdAlmacen)?.Nombre ?? $"Almacén {x.IdAlmacen}";
                    var porcentaje = totalGlobal > 0m ? Math.Round((double)(x.Venta / totalGlobal) * 100, 2) : 0;
                    return new ReporteTotalTiendasDTO
                    {
                        IdAlmacen = x.IdAlmacen,
                        Tienda = nombre,
                        Venta = x.Venta,
                        Porcentaje = porcentaje
                    };
                })
                .OrderBy(r => r.Venta)
                .ToList();

            return resultado;
        }

        [HttpGet("reporte-ventas-dia-quincena-mes")]
        public async Task<ActionResult<List<ReporteVentasDiaQuincenaMesDTO>>> GetReporteVentasDiaQuincenaMes(
            [FromQuery] DateTime fecha,
            [FromQuery] int? idAlmacen // ← filtro opcional
        )
        {
            var diaRef = fecha.Date;
            var mesInicio = new DateTime(diaRef.Year, diaRef.Month, 1);
            var mesFinExcl = mesInicio.AddMonths(1);

            // Quincena que contiene la fecha de referencia:
            //   día 1-15  → del 1 al 15
            //   día 16-fin → del 16 a fin de mes
            DateTime quinInicio, quinFinExcl;
            if (diaRef.Day <= 15)
            {
                quinInicio = mesInicio;
                quinFinExcl = mesInicio.AddDays(15); // hasta el día 15 inclusive
            }
            else
            {
                quinInicio = mesInicio.AddDays(15); // día 16
                quinFinExcl = mesFinExcl;
            }

            var almacenesActivos = await ObtenerIdsAlmacenesActivosAsync();

            // Se consulta todo el mes una sola vez y luego se reparte en día / quincena / mes.
            var ventasQuery = _context.VCierreVentaDiaria1s
                .AsNoTracking()
                .Where(v => v.Fecha >= mesInicio && v.Fecha < mesFinExcl)
                .Where(v => !idAlmacen.HasValue || v.IdAlmacen == idAlmacen.Value);

            // Excluir documentos anulados (misma lógica que reporte-total-tiendas)
            ventasQuery = from v in ventasQuery
                          join c in _context.ComprobanteDeVentaCabeceras
                              on new { v.IdAlmacen, v.Serie, v.Numero, IdCajero = v.IdCajero, Total = v.Total }
                              equals new { c.IdAlmacen, c.Serie, c.Numero, IdCajero = c.IdCajero, Total = c.Total }
                          where c.Fecha >= v.Fecha.Date && c.Fecha < v.Fecha.Date.AddDays(1)
                                && !(c.Estado == "A" &&
                                     (string.IsNullOrEmpty(c.GeneroNc) || c.ExcluirDeEstadisticas) &&
                                     c.FechaHoraUsuarioAnula.HasValue &&
                                     c.FechaHoraUsuarioAnula.Value.Date == v.Fecha.Date)
                          select v;

            var ventas = CajaVentasDiariasService.DistinctVentasDiarias(await ventasQuery.ToListAsync())
                .Where(v => almacenesActivos.Contains(v.IdAlmacen))
                .ToList();

            var porAlmacen = ventas
                .GroupBy(v => v.IdAlmacen)
                .Select(g =>
                {
                    decimal dia = 0m, quincena = 0m, mes = 0m;
                    foreach (var v in g)
                    {
                        var tipo = v.Descripcion.Split(' ')[0];
                        decimal monto = tipo switch
                        {
                            "Efectivo" => v.Soles - (v.Vuelto ?? 0m),
                            "Tarjeta" => v.Soles,
                            "Online" => v.Soles,
                            _ => 0m
                        };

                        var f = v.Fecha.Date;
                        mes += monto;
                        if (f >= quinInicio && f < quinFinExcl)
                            quincena += monto;
                        if (f == diaRef)
                            dia += monto;
                    }
                    return new { IdAlmacen = g.Key, Dia = dia, Quincena = quincena, Mes = mes };
                })
                .ToList();

            var ids = porAlmacen.Select(x => x.IdAlmacen).ToList();
            var nombres = await _context.Almacens
                .Where(a => ids.Contains(a.IdAlmacen))
                .Select(a => new { a.IdAlmacen, a.Nombre })
                .ToListAsync();

            var resultado = porAlmacen
                .Select(x => new ReporteVentasDiaQuincenaMesDTO
                {
                    IdAlmacen = x.IdAlmacen,
                    Tienda = nombres.FirstOrDefault(n => n.IdAlmacen == x.IdAlmacen)?.Nombre ?? $"Almacén {x.IdAlmacen}",
                    VentaDia = x.Dia,
                    VentaQuincena = x.Quincena,
                    VentaMes = x.Mes
                })
                .OrderByDescending(r => r.VentaMes)
                .ToList();

            return resultado;
        }

        [HttpGet("reporte-utilidad-tiendas")]
        public async Task<ActionResult<List<ReporteUtilidadTiendasDTO>>> GetReporteUtilidadTiendas(
            [FromQuery] DateTime desde,
            [FromQuery] DateTime hasta,
            [FromQuery] int? idAlmacen
        )
        {
            var desdeDate = desde.Date;
            var hastaExcl = hasta.Date.AddDays(1);
            var almacenesActivos = await ObtenerIdsAlmacenesActivosAsync();

            // ========== CÁLCULO DE VENTAS (igual que reporte-total-tiendas) ==========
            var ventasQuery = _context.VCierreVentaDiaria1s
                .AsNoTracking()
                .Where(v => v.Fecha >= desdeDate && v.Fecha < hastaExcl)
                .Where(v => !idAlmacen.HasValue || v.IdAlmacen == idAlmacen.Value);

            // Excluir documentos anulados según la misma lógica que reporte-total-tiendas
            ventasQuery = from v in ventasQuery
                          join c in _context.ComprobanteDeVentaCabeceras
                              on new { v.IdAlmacen, v.Serie, v.Numero, IdCajero = v.IdCajero, Total = v.Total }
                              equals new { c.IdAlmacen, c.Serie, c.Numero, IdCajero = c.IdCajero, Total = c.Total }
                          where c.Fecha >= v.Fecha.Date && c.Fecha < v.Fecha.Date.AddDays(1)
                                && !(c.Estado == "A" &&
                                     (string.IsNullOrEmpty(c.GeneroNc) || c.ExcluirDeEstadisticas) &&
                                     c.FechaHoraUsuarioAnula.HasValue &&
                                     c.FechaHoraUsuarioAnula.Value.Date == v.Fecha.Date)
                          select v;

            var ventas = CajaVentasDiariasService.DistinctVentasDiarias(await ventasQuery.ToListAsync())
                .Where(v => almacenesActivos.Contains(v.IdAlmacen))
                .ToList();

            var montosVenta = ventas
                .GroupBy(v => v.IdAlmacen)
                .Select(g =>
                {
                    decimal vEfectivo = 0m, vTarjeta = 0m;
                    foreach (var v in g)
                    {
                        var tipo = v.Descripcion.Split(' ')[0];
                        switch (tipo)
                        {
                            case "Efectivo":
                                vEfectivo += v.Soles - (v.Vuelto ?? 0m);
                                break;
                            case "Tarjeta":
                            case "Online":
                                vTarjeta += v.Soles;
                                break;
                        }
                    }
                    return new { IdAlmacen = g.Key, Venta = vEfectivo + vTarjeta };
                })
                .ToDictionary(x => x.IdAlmacen, x => x.Venta);

            // ========== CÁLCULO DE COSTOS ==========
            var lineas =
                from d in _context.VDetallesVentas
                where d.Fecha >= desdeDate && d.Fecha < hastaExcl
                      && (!idAlmacen.HasValue || d.IdAlmacen == idAlmacen.Value)
                select new
                {
                    d.IdAlmacen,
                    d.Almacen,
                    Total = d.Total ?? 0m,
                    CostoLineaBruto = (d.Costo ?? 0m) != 0m
                        ? (d.Costo ?? 0m)
                        : (d.PrecioCompra * (decimal)(d.Cantidad ?? 0))
                };

            var montosCosto = await
                (from x in lineas
                 where almacenesActivos.Contains(x.IdAlmacen)
                 let costoAjustado = x.Total >= 0m ? x.CostoLineaBruto : -x.CostoLineaBruto
                 group new { x.Total, costoAjustado } by new { x.IdAlmacen, x.Almacen } into g
                 select new
                 {
                     g.Key.IdAlmacen,
                     Tienda = g.Key.Almacen,
                     Costo = g.Sum(s => s.costoAjustado)
                 })
                .ToListAsync();

            // ========== COMBINAR VENTAS Y COSTOS ==========
            var montos = montosCosto
                .Select(x => new
                {
                    x.IdAlmacen,
                    x.Tienda,
                    Venta = montosVenta.ContainsKey(x.IdAlmacen) ? montosVenta[x.IdAlmacen] : 0m,
                    x.Costo
                })
                .ToList();

            var totalVenta = montos.Sum(x => x.Venta);

            var resultado = montos
                .Select(x =>
                {
                    var utilidadMonto = x.Venta - x.Costo;
                    var pUtil = x.Venta != 0m ? Math.Round((double)(utilidadMonto / x.Venta) * 100, 2) : 0;
                    var pVenta = totalVenta > 0m ? Math.Round((double)(x.Venta / totalVenta) * 100, 2) : 0;

                    return new ReporteUtilidadTiendasDTO
                    {
                        IdAlmacen = x.IdAlmacen,
                        Tienda = x.Tienda,
                        Utilidad = Math.Round(utilidadMonto, 2),
                        PorcentajeUtilidad = pUtil,
                        Venta = Math.Round(x.Venta, 2),
                        PorcentajeVenta = pVenta
                    };
                })
                .OrderByDescending(r => r.Venta)
                .ToList();

            return resultado;
        }

        [HttpGet("reporte-pagos-tarjeta-online")]
        [Authorize]
        public async Task<IActionResult> ReportePagosTarjetaOnline(
            [FromQuery] DateTime? desde,
            [FromQuery] DateTime? hasta,
            [FromQuery] string? razonSocial)
        {
            var fechaInicio = (desde ?? DateTime.Today).Date;
            var fechaFin = (hasta ?? DateTime.Today).Date;
            if (fechaFin < fechaInicio)
                fechaFin = fechaInicio;
            var fechaFinExclusiva = fechaFin.AddDays(1);
            var razonSocialFiltro = string.IsNullOrWhiteSpace(razonSocial) ? null : razonSocial.Trim();

            var registros = await (from cabecera in _context.ComprobanteDeVentaCabeceras.AsNoTracking()
                                   join pago in _context.VDetallePagoVenta1s.AsNoTracking()
                                       on cabecera.IdComprobante equals pago.IdComprobante
                                   join tipo in _context.TipoPagoVenta.AsNoTracking()
                                       on pago.IdTipoPagoVenta equals tipo.IdTipoPagoVenta
                                   join almacen in _context.Almacens.AsNoTracking()
                                       on cabecera.IdAlmacen equals almacen.IdAlmacen
                                   join usuario in _context.Usuarios.AsNoTracking()
                                       on cabecera.IdCajero equals usuario.IdUsuario into usuariosJoin
                                   from usuario in usuariosJoin.DefaultIfEmpty()
                                   where cabecera.Fecha >= fechaInicio
                                         && cabecera.Fecha < fechaFinExclusiva
                                         && almacen.Estado
                                         && (razonSocialFiltro == null || almacen.RazonSocial == razonSocialFiltro)
                                         && !(cabecera.Estado == "A" && (cabecera.GeneroNc == null || cabecera.ExcluirDeEstadisticas))
                                         && (tipo.Tipo == "Tarjeta" || tipo.Tipo == "Online")
                                   select new
                                   {
                                       cabecera.IdComprobante,
                                       cabecera.Fecha,
                                       cabecera.Serie,
                                       cabecera.Numero,
                                       cabecera.IdTipoDocumento,
                                       cabecera.IdAlmacen,
                                       AlmacenNombre = almacen.Nombre,
                                       cabecera.IdCajero,
                                       CajeroNombre = usuario != null ? usuario.Nombre : null,
                                       cabecera.Estado,
                                       pago.Soles,
                                       pago.Dolares,
                                       pago.Datos,
                                       tipo.IdTipoPagoVenta,
                                       Tipo = tipo.Tipo,
                                       Metodo = tipo.Descripcion
                                   }).ToListAsync();

            var totales = registros
                .GroupBy(r => new { r.IdTipoPagoVenta, r.Tipo, r.Metodo })
                .Select(g => new PagoTarjetaOnlineResumenDTO
                {
                    IdTipoPagoVenta = g.Key.IdTipoPagoVenta,
                    Tipo = g.Key.Tipo,
                    Descripcion = g.Key.Metodo,
                    TotalSoles = g.Sum(x => x.Soles),
                    TotalDolares = g.Sum(x => x.Dolares),
                    CantidadOperaciones = g.Count()
                })
                .OrderBy(t => t.Tipo)
                .ThenBy(t => t.Descripcion)
                .ToList();

            var detalles = registros
                .OrderBy(r => r.Fecha)
                .ThenBy(r => r.Serie)
                .ThenBy(r => r.Numero)
                .Select(r => new PagoTarjetaOnlineDetalleDTO
                {
                    IdComprobante = r.IdComprobante,
                    Fecha = r.Fecha,
                    Serie = r.Serie,
                    Numero = r.Numero,
                    IdTipoDocumento = r.IdTipoDocumento,
                    Metodo = r.Metodo,
                    Tipo = r.Tipo,
                    Soles = r.Soles,
                    Dolares = r.Dolares,
                    CodigoOperacion = r.Datos,
                    IdAlmacen = r.IdAlmacen,
                    Almacen = r.AlmacenNombre,
                    IdCajero = r.IdCajero,
                    Cajero = r.CajeroNombre ?? string.Empty,
                    Estado = r.Estado
                })
                .ToList();

            var respuesta = new ReportePagosTarjetaOnlineResponseDTO
            {
                Totales = totales,
                Detalles = detalles
            };

            return Ok(respuesta);
        }

        // Categorías y costo fijo Izipay (soles) por movimiento
        private const string CatQr = "QR YAPE/PLIN";
        private const string CatLocal = "DÉBITO/CRÉDITO LOCAL";
        private const string CatExtranjera = "TARJETAS EXTRANJERAS";
        private const decimal CostoQr = 0.59m;
        private const decimal CostoLocal = 2.35m;
        private const decimal CostoExtranjera = 5.88m;

        private static readonly string[] CategoriasIzipayOrden = { CatQr, CatLocal, CatExtranjera };

        private static (string Categoria, decimal Costo)? MapearCategoriaIzipay(int idTipoPagoVenta)
        {
            return idTipoPagoVenta switch
            {
                9 => (CatQr, CostoQr),          // Online Yape
                11 => (CatQr, CostoQr),         // Online Plin
                4 => (CatLocal, CostoLocal),    // Tarjeta Visa (débito/crédito local)
                5 => (CatExtranjera, CostoExtranjera), // MasterCard
                6 => (CatExtranjera, CostoExtranjera), // American Express
                7 => (CatExtranjera, CostoExtranjera), // Diners Club
                _ => null                       // 10 (transferencia) y otros: sin comisión
            };
        }

        private static ComisionIzipayGrupoDTO ConstruirGrupo(
            string nombre,
            IEnumerable<(string Categoria, decimal Costo, decimal Soles)> movimientos)
        {
            var filas = CategoriasIzipayOrden
                .Select(cat =>
                {
                    var delGrupo = movimientos.Where(m => m.Categoria == cat).ToList();
                    var costo = delGrupo.Count > 0 ? delGrupo[0].Costo : ObtenerCostoPorCategoria(cat);
                    return new ComisionIzipayFilaDTO
                    {
                        Categoria = cat,
                        Movimientos = delGrupo.Count,
                        Bruto = delGrupo.Sum(m => m.Soles),
                        Comision = delGrupo.Count * costo
                    };
                })
                .ToList();

            return new ComisionIzipayGrupoDTO { Nombre = nombre, Filas = filas };
        }

        private static decimal ObtenerCostoPorCategoria(string categoria) => categoria switch
        {
            CatQr => CostoQr,
            CatLocal => CostoLocal,
            CatExtranjera => CostoExtranjera,
            _ => 0m
        };

        [HttpGet("reporte-comisiones-izipay")]
        [Authorize]
        public async Task<IActionResult> ReporteComisionesIzipay(
            [FromQuery] int anio,
            [FromQuery] int mes)
        {
            var userIdClaim = User.FindFirst("userId")?.Value;
            if (!int.TryParse(userIdClaim, out var userId))
                return Forbid();

            var usuariosAutorizados = new[] { 4004, 4023, 4033 };
            if (!usuariosAutorizados.Contains(userId))
                return Forbid();

            if (anio < 2000 || mes < 1 || mes > 12)
                return BadRequest("Año o mes inválido.");

            var fechaInicio = new DateTime(anio, mes, 1);
            var fechaFinExclusiva = fechaInicio.AddMonths(1);

            var tiposIzipay = new[] { 9, 11, 4, 5, 6, 7 };

            var registros = await (from cabecera in _context.ComprobanteDeVentaCabeceras.AsNoTracking()
                                   join pago in _context.VDetallePagoVenta1s.AsNoTracking()
                                       on cabecera.IdComprobante equals pago.IdComprobante
                                   join almacen in _context.Almacens.AsNoTracking()
                                       on cabecera.IdAlmacen equals almacen.IdAlmacen
                                   where cabecera.Fecha >= fechaInicio
                                         && cabecera.Fecha < fechaFinExclusiva
                                         && cabecera.Estado != "A"
                                         && almacen.Estado
                                         && tiposIzipay.Contains(pago.IdTipoPagoVenta)
                                   select new
                                   {
                                       pago.IdTipoPagoVenta,
                                       pago.Soles,
                                       almacen.Nombre,
                                       almacen.RazonSocial
                                   }).ToListAsync();

            var movimientos = registros
                .Select(r =>
                {
                    var map = MapearCategoriaIzipay(r.IdTipoPagoVenta);
                    return new
                    {
                        Categoria = map!.Value.Categoria,
                        Costo = map.Value.Costo,
                        r.Soles,
                        Almacen = string.IsNullOrWhiteSpace(r.Nombre) ? "(SIN NOMBRE)" : r.Nombre.Trim(),
                        RazonSocial = string.IsNullOrWhiteSpace(r.RazonSocial) ? "(SIN RAZÓN SOCIAL)" : r.RazonSocial.Trim()
                    };
                })
                .Where(m => m.Categoria != null)
                .ToList();

            var respuesta = new ReporteComisionIzipayResponseDTO
            {
                Anio = anio,
                Mes = mes,
                Total = ConstruirGrupo(
                    "TOTAL GENERAL",
                    movimientos.Select(m => (m.Categoria, m.Costo, m.Soles))),
                PorRazonSocial = movimientos
                    .GroupBy(m => m.RazonSocial)
                    .OrderBy(g => g.Key)
                    .Select(g => ConstruirGrupo(g.Key, g.Select(m => (m.Categoria, m.Costo, m.Soles))))
                    .Where(g => g.TotalMovimientos > 0)
                    .ToList(),
                PorAlmacen = movimientos
                    .GroupBy(m => m.Almacen)
                    .OrderBy(g => g.Key)
                    .Select(g => ConstruirGrupo(g.Key, g.Select(m => (m.Categoria, m.Costo, m.Soles))))
                    .Where(g => g.TotalMovimientos > 0)
                    .ToList()
            };

            return Ok(respuesta);
        }

        [HttpGet("reporte-comisiones-izipay-anual")]
        [Authorize]
        public async Task<IActionResult> ReporteComisionesIzipayAnual(
            [FromQuery] int anioDesde,
            [FromQuery] int anioHasta)
        {
            var userIdClaim = User.FindFirst("userId")?.Value;
            if (!int.TryParse(userIdClaim, out var userId))
                return Forbid();

            var usuariosAutorizados = new[] { 4004, 4023, 4033 };
            if (!usuariosAutorizados.Contains(userId))
                return Forbid();

            if (anioDesde < 2000 || anioHasta < 2000 || anioDesde > anioHasta)
                return BadRequest("Rango de años inválido.");

            var fechaInicio = new DateTime(anioDesde, 1, 1);
            var fechaFinExclusiva = new DateTime(anioHasta, 1, 1).AddYears(1);

            var tiposIzipay = new[] { 9, 11, 4, 5, 6, 7 };

            var registros = await (from cabecera in _context.ComprobanteDeVentaCabeceras.AsNoTracking()
                                   join pago in _context.VDetallePagoVenta1s.AsNoTracking()
                                       on cabecera.IdComprobante equals pago.IdComprobante
                                   join almacen in _context.Almacens.AsNoTracking()
                                       on cabecera.IdAlmacen equals almacen.IdAlmacen
                                   where cabecera.Fecha >= fechaInicio
                                         && cabecera.Fecha < fechaFinExclusiva
                                         && cabecera.Estado != "A"
                                         && almacen.Estado
                                         && tiposIzipay.Contains(pago.IdTipoPagoVenta)
                                   select new
                                   {
                                       cabecera.Fecha,
                                       pago.IdTipoPagoVenta,
                                       pago.Soles
                                   }).ToListAsync();

            var movimientos = registros
                .Select(r =>
                {
                    var map = MapearCategoriaIzipay(r.IdTipoPagoVenta);
                    return new
                    {
                        Anio = r.Fecha.Year,
                        Categoria = map!.Value.Categoria,
                        Costo = map.Value.Costo,
                        r.Soles
                    };
                })
                .ToList();

            var respuesta = new ReporteComisionIzipayAnualResponseDTO
            {
                AnioDesde = anioDesde,
                AnioHasta = anioHasta,
                PorAnio = movimientos
                    .GroupBy(m => m.Anio)
                    .OrderBy(g => g.Key)
                    .Select(g => ConstruirGrupo(g.Key.ToString(), g.Select(m => (m.Categoria, m.Costo, m.Soles))))
                    .Where(g => g.TotalMovimientos > 0)
                    .ToList(),
                Total = ConstruirGrupo(
                    "TOTAL GENERAL",
                    movimientos.Select(m => (m.Categoria, m.Costo, m.Soles)))
            };

            return Ok(respuesta);
        }

        [HttpPost("reporte-articulos-rango")]
        [Authorize(Roles = "ADMINISTRADOR,ALMACEN,CAJERO")]
        public async Task<IActionResult> ObtenerReporteArticulosRango([FromBody] ReporteArticulosRangoRequest req)
        {
            if (req.Ids == null || req.Ids.Count == 0)
                return BadRequest("Debe enviar al menos un código de artículo.");

            var cargo = User.FindFirst("Cargo")?.Value ?? string.Empty;
            var esAdministrador = string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase);
            var esCajero = string.Equals(cargo, "CAJERO", StringComparison.OrdinalIgnoreCase);
            var puedeVerPrecioCompra = esAdministrador;
            var puedeVerStockPrincipal = esAdministrador
                || string.Equals(cargo, "ALMACEN", StringComparison.OrdinalIgnoreCase);

            int? idAlmacenFiltro = null;
            if (esCajero)
            {
                var userIdClaim = User.FindFirst("userId")?.Value;
                if (!int.TryParse(userIdClaim, out var userId))
                    return Forbid();

                idAlmacenFiltro = await _context.Usuarios
                    .AsNoTracking()
                    .Where(u => u.IdUsuario == userId)
                    .Select(u => u.IdPersonalNavigation.IdAlmacen)
                    .FirstOrDefaultAsync();

                if (!idAlmacenFiltro.HasValue || idAlmacenFiltro.Value == 0)
                    return Forbid("No se pudo determinar el almacén del cajero.");
            }

            var desde = req.Desde.Date;
            var hasta = req.Hasta.Date;
            var hastaExclusiva = hasta.AddDays(1);

            // Meses del rango
            var meses = new List<Models.Reportes.MesColDTO>();
            var cursor = new DateTime(desde.Year, desde.Month, 1);
            var fin = new DateTime(hasta.Year, hasta.Month, 1);
            while (cursor <= fin)
            {
                meses.Add(new Models.Reportes.MesColDTO
                {
                    Year = cursor.Year,
                    Month = cursor.Month,
                    Label = System.Globalization.CultureInfo
                                .GetCultureInfo("es-PE")
                                .DateTimeFormat
                                .GetAbbreviatedMonthName(cursor.Month)
                                .ToUpperInvariant().Replace(".", "")
                });
                cursor = cursor.AddMonths(1);
            }

            var principalIds = await _context.Almacens
                .AsNoTracking()
                .Where(a => a.Nombre != null && a.Nombre.Trim().ToUpper() == "PRINCIPAL")
                .Select(a => a.IdAlmacen)
                .ToListAsync();

            // Catálogos
            var almacenesDic = await _context.Almacens
                .AsNoTracking()
                .Where(a => a.Estado && !principalIds.Contains(a.IdAlmacen))
                .ToDictionaryAsync(a => a.IdAlmacen, a => a.Nombre);

            // Solo almacenes habilitados (Estado=1); evita filas huérfanas con Id numérico
            var almacenesActivosIds = almacenesDic.Keys.ToList();

            var arts = await _context.Articulos
                .AsNoTracking()
                .Where(a => req.Ids.Contains(a.IdArticulo))
                .Select(a => new { a.IdArticulo, a.Descripcion, a.PrecioCompra, a.PrecioVenta, a.Talla })
                .ToListAsync();

            // Ventas por mes x almacén (excluye comprobantes anulados sin NC o marcados para excluir)
            var ventas = await _context.ComprobanteDeVentaDetalles
                .AsNoTracking()
                .Where(d => req.Ids.Contains(d.IdArticulo)
                         && d.IdComprobanteNavigation.Fecha >= desde
                         && d.IdComprobanteNavigation.Fecha < hastaExclusiva
                         && !principalIds.Contains(d.IdComprobanteNavigation.IdAlmacen)
                         && almacenesActivosIds.Contains(d.IdComprobanteNavigation.IdAlmacen)
                         && (!idAlmacenFiltro.HasValue || d.IdComprobanteNavigation.IdAlmacen == idAlmacenFiltro.Value)
                         && !(d.IdComprobanteNavigation.Estado == "A"
                              && (string.IsNullOrEmpty(d.IdComprobanteNavigation.GeneroNc)
                                  || d.IdComprobanteNavigation.ExcluirDeEstadisticas)))
                .Select(d => new {
                    d.IdArticulo,
                    d.IdComprobanteNavigation.IdAlmacen,
                    Mes = new DateTime(d.IdComprobanteNavigation.Fecha.Year, d.IdComprobanteNavigation.Fecha.Month, 1),
                    Cant = d.Cantidad
                })
                .GroupBy(x => new { x.IdArticulo, x.IdAlmacen, x.Mes })
                .Select(g => new {
                    g.Key.IdArticulo,
                    g.Key.IdAlmacen,
                    g.Key.Mes,
                    Cant = g.Sum(x => x.Cant)
                })
                .ToListAsync();

            // Ingresos tomados desde Kardex para incluir cualquier movimiento que sume stock en el almacén
            var ingresosRaw = await _context.Kardices
                .AsNoTracking()
                .Where(k => req.Ids.Contains(k.IdArticulo)
                            && k.TipoMovimiento == "I"
                            && (k.Origen == null || !EF.Functions.Like(k.Origen, "ANULACIÓN%"))
                            && (k.Origen == null || !EF.Functions.Like(k.Origen, "Movimiento Almacen%"))
                            && (k.Origen == null || !EF.Functions.Like(k.Origen, "NC:%"))
                            && k.Fecha >= desde
                            && k.Fecha < hastaExclusiva
                            && !principalIds.Contains(k.IdAlmacen)
                            && almacenesActivosIds.Contains(k.IdAlmacen)
                            && (!idAlmacenFiltro.HasValue || k.IdAlmacen == idAlmacenFiltro.Value))
                .Select(k => new
                {
                    k.IdArticulo,
                    k.IdAlmacen,
                    k.Cantidad,
                    k.Fecha,
                    k.Origen
                })
                .ToListAsync();

            var ingresos = ingresosRaw
                .Select(x => new
                {
                    x.IdArticulo,
                    x.IdAlmacen,
                    x.Cantidad,
                    x.Fecha,
                    // Para Sobrantes de Toma de Inventario el "Nro:" es el número del inventario,
                    // no un IdMovimiento de MovimientosCabecera. No extraer para evitar falsos anulados.
                    MovimientoId = (x.Origen != null && x.Origen.StartsWith("Sobrante", StringComparison.OrdinalIgnoreCase))
                        ? (int?)null
                        : TryObtenerIdMovimiento(x.Origen)
                })
                .ToList();

            var movimientoIds = ingresos
                .Where(x => x.MovimientoId.HasValue)
                .Select(x => x.MovimientoId!.Value)
                .Distinct()
                .ToList();

            var movimientosAnulados = new HashSet<int>();
            if (movimientoIds.Count > 0)
            {
                var idsAnulados = await _context.MovimientosCabeceras
                    .AsNoTracking()
                    .Where(m => movimientoIds.Contains(m.IdMovimiento)
                                && m.Estado != null
                                && m.Estado.Trim().ToUpper() == "A")
                    .Select(m => m.IdMovimiento)
                    .ToListAsync();

                movimientosAnulados = idsAnulados.ToHashSet();
            }

            var ingresosFiltrados = ingresos
                .Where(x => !x.MovimientoId.HasValue || !movimientosAnulados.Contains(x.MovimientoId.Value))
                .Select(x => new
                {
                    x.IdArticulo,
                    x.IdAlmacen,
                    x.Cantidad,
                    x.Fecha
                })
                .ToList();

            var ingresosAggBruto = ingresosFiltrados
                .GroupBy(x => new { x.IdArticulo, x.IdAlmacen })
                .Select(g => new {
                    g.Key.IdArticulo,
                    g.Key.IdAlmacen,
                    Cant = g.Sum(x => x.Cantidad),
                    Fch = g.Min(x => x.Fecha)
                })
                .ToList();

            // Egresos (Faltantes por Toma de Inventario, Transferencias de egreso, Guías de salida) - se restan del ingreso
            var egresosRaw = await _context.Kardices
                .AsNoTracking()
                .Where(k => req.Ids.Contains(k.IdArticulo)
                            && k.TipoMovimiento == "E"
                            && k.Origen != null
                            && !EF.Functions.Like(k.Origen, "Venta:%")
                            && !EF.Functions.Like(k.Origen, "ANULA%")
                            && k.Fecha >= desde
                            && k.Fecha < hastaExclusiva
                            && !principalIds.Contains(k.IdAlmacen)
                            && almacenesActivosIds.Contains(k.IdAlmacen)
                            && (!idAlmacenFiltro.HasValue || k.IdAlmacen == idAlmacenFiltro.Value))
                .GroupBy(k => new { k.IdArticulo, k.IdAlmacen })
                .Select(g => new {
                    g.Key.IdArticulo,
                    g.Key.IdAlmacen,
                    Cant = g.Sum(x => x.Cantidad)
                })
                .ToListAsync();

            var egresosDict = egresosRaw
                .ToDictionary(x => (x.IdArticulo, x.IdAlmacen), x => x.Cant);

            // Ingreso Neto = Ingreso Bruto - Egresos (Faltantes, Transferencias, Guías de Salida)
            var ingresosAgg = ingresosAggBruto
                .Select(x => new {
                    x.IdArticulo,
                    x.IdAlmacen,
                    Cant = x.Cant - (egresosDict.TryGetValue((x.IdArticulo, x.IdAlmacen), out var egreso) ? egreso : 0),
                    x.Fch
                })
                .ToList();

            // Stock actual (excluyendo PRINCIPAL y almacenes deshabilitados)
            var stock = await _context.StockAlmacens
                .AsNoTracking()
                .Where(s => req.Ids.Contains(s.IdArticulo)
                            && !principalIds.Contains(s.IdAlmacen)
                            && almacenesActivosIds.Contains(s.IdAlmacen)
                            && (!idAlmacenFiltro.HasValue || s.IdAlmacen == idAlmacenFiltro.Value))
                .GroupBy(s => new { s.IdArticulo, s.IdAlmacen })
                .Select(g => new { g.Key.IdArticulo, g.Key.IdAlmacen, Stock = g.Sum(s => s.Stock) })
                .ToListAsync();

            // Stock en almacén(es) PRINCIPAL (por nombre, no ID fijo)
            var stockPrincipal = principalIds.Count == 0
                ? new Dictionary<string, int>()
                : await _context.StockAlmacens
                    .AsNoTracking()
                    .Where(s => req.Ids.Contains(s.IdArticulo)
                                && principalIds.Contains(s.IdAlmacen))
                    .GroupBy(s => s.IdArticulo)
                    .Select(g => new { IdArticulo = g.Key, Stock = g.Sum(s => s.Stock) })
                    .ToDictionaryAsync(x => x.IdArticulo, x => x.Stock);

            var respuesta = new List<Models.Reportes.ReporteArticuloRangoDTO>();

            foreach (var art in arts)
            {
                // almacenes involucrados (solo habilitados: ya filtrados en ventas/ingresos/stock)
                var almacenesArt = ventas.Where(v => v.IdArticulo == art.IdArticulo).Select(v => v.IdAlmacen)
                    .Concat(ingresosAgg.Where(i => i.IdArticulo == art.IdArticulo).Select(i => i.IdAlmacen))
                    .Concat(stock.Where(s => s.IdArticulo == art.IdArticulo).Select(s => s.IdAlmacen))
                    .Distinct()
                    .Where(id => almacenesDic.ContainsKey(id))
                    .ToList();

                var filas = new List<Models.Reportes.FilaAlmacenDTO>();

                foreach (var idAlm in almacenesArt)
                {
                    var nombre = almacenesDic[idAlm];

                    var ing = ingresosAgg.FirstOrDefault(i => i.IdArticulo == art.IdArticulo && i.IdAlmacen == idAlm);
                    var st = stock.FirstOrDefault(s => s.IdArticulo == art.IdArticulo && s.IdAlmacen == idAlm);

                    var ventasAlm = ventas
                        .Where(v => v.IdArticulo == art.IdArticulo && v.IdAlmacen == idAlm)
                        .ToDictionary(v => $"{v.Mes:yyyyMM}", v => v.Cant);

                    var fila = new Models.Reportes.FilaAlmacenDTO
                    {
                        NombreAlmacen = nombre,
                        Codigo = art.IdArticulo,
                        Ingreso = ing?.Cant ?? 0,
                        FechaPrimerIngreso = ing?.Fch,
                        Stock = st?.Stock ?? 0,
                        PC = puedeVerPrecioCompra ? art.PrecioCompra : 0,
                        PV = art.PrecioVenta
                    };

                    // completar todos los meses
                    foreach (var m in meses)
                    {
                        var key = $"{m.Year:D4}{m.Month:D2}";
                        fila.VentasPorMes[key] = ventasAlm.TryGetValue(key, out var cant) ? cant : 0;
                    }

                    fila.TotalVentas = fila.VentasPorMes.Values.Sum();
                    // % Mercadería vendida = Ventas / (Ventas + Stock) * 100 (sell-through)
                    var disponibleFila = fila.TotalVentas + fila.Stock;
                    fila.PorcentajeVendida = disponibleFila > 0
                        ? Math.Round((decimal)fila.TotalVentas / disponibleFila * 100m, 2)
                        : 0m;

                    filas.Add(fila);
                }

                // Totales
                var tot = new Models.Reportes.TotalesFilaDTO
                {
                    Ingreso = filas.Sum(f => f.Ingreso),
                    Stock = filas.Sum(f => f.Stock)
                };
                foreach (var m in meses)
                {
                    var key = $"{m.Year:D4}{m.Month:D2}";
                    tot.VentasPorMes[key] = filas.Sum(f => f.VentasPorMes[key]);
                }
                tot.TotalVentas = tot.VentasPorMes.Values.Sum();
                var disponibleTot = tot.TotalVentas + tot.Stock;
                tot.PorcentajeVendida = disponibleTot > 0
                    ? Math.Round((decimal)tot.TotalVentas / disponibleTot * 100m, 2)
                    : 0m;

                var descConTalla = art.Descripcion;
                if (!string.IsNullOrWhiteSpace(art.Talla) &&
                    !art.Talla.Equals("No Aplica", StringComparison.OrdinalIgnoreCase) &&
                    !descConTalla.Contains(art.Talla, StringComparison.OrdinalIgnoreCase))
                {
                    descConTalla = $"{descConTalla} {art.Talla}".Trim();
                }

                respuesta.Add(new Models.Reportes.ReporteArticuloRangoDTO
                {
                    IdArticulo = art.IdArticulo,
                    Descripcion = descConTalla,
                    PrecioCompra = puedeVerPrecioCompra ? art.PrecioCompra : 0,
                    PrecioVenta = art.PrecioVenta,
                    Meses = meses,
                    Filas = filas.OrderBy(f => f.NombreAlmacen).ToList(),
                    Totales = tot,
                    StockPrincipal = puedeVerStockPrincipal && stockPrincipal.TryGetValue(art.IdArticulo, out var stPrinc) ? stPrinc : 0
                });
            }

            return Ok(respuesta);
        }

        [HttpGet("reporte-avance-por-hora")]
        [Authorize]
        public async Task<ActionResult<ReporteAvanceHoraDTO>> GetReporteAvancePorHora(
            [FromQuery] DateTime? desde,
            [FromQuery] DateTime? hasta,
            [FromQuery] int? idAlmacen)
        {
            var cargo = User.FindFirst("Cargo")?.Value;
            var idAlmacenClaim = User.FindFirst("IdAlmacen")?.Value;

            int? idAlmacenForzado = null;
            if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(idAlmacenClaim, out var idAlmClaim))
            {
                idAlmacenForzado = idAlmClaim;
            }

            var resultado = await _reporteAvanceHoraProvider.ObtenerReporteAsync(
                desde,
                hasta,
                idAlmacen,
                idAlmacenForzado,
                HttpContext.RequestAborted);

            return Ok(resultado);
        }

        [HttpGet("list")]
        [Authorize]
        public async Task<IActionResult> ListarVentas(
            [FromQuery] int? idAlmacen,
            [FromQuery] DateTime? desde,
            [FromQuery] DateTime? hasta,
            // acepta ambos nombres desde el cliente: tipoDoc e idTipoDoc
            [FromQuery(Name = "tipoDoc")] int? tipoDoc,
            [FromQuery(Name = "idTipoDoc")] int? idTipoDocAlias,
            // opcional: buscar por documento del cliente
            [FromQuery] string? dniruc,
            // opcional: filtrar por cajero (IdUsuario)
            [FromQuery] int? idUsuario,
            // NUEVO: filtros múltiples (IDs separados por coma)
            [FromQuery] string? almacenIds,
            [FromQuery] string? tipoDocIds
        )
        {
            var inicio = (desde?.Date) ?? DateTime.Today;
            var finExcl = ((hasta?.Date) ?? inicio).AddDays(1);

            var query = _context.VVenta1s.Where(v => v.Fecha >= inicio && v.Fecha < finExcl);

            // Parsear almacenIds múltiples
            List<int>? listaAlmacenIds = null;
            if (!string.IsNullOrWhiteSpace(almacenIds))
            {
                listaAlmacenIds = almacenIds.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => int.TryParse(s.Trim(), out var id) ? id : 0)
                    .Where(id => id > 0)
                    .ToList();
            }

            // Parsear tipoDocIds múltiples
            List<int>? listaTipoDocIds = null;
            if (!string.IsNullOrWhiteSpace(tipoDocIds))
            {
                listaTipoDocIds = tipoDocIds.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => int.TryParse(s.Trim(), out var id) ? id : 0)
                    .Where(id => id > 0)
                    .ToList();
            }

            // Filtro por almacén según cargo
            var cargo = User.FindFirst("Cargo")?.Value ?? string.Empty;
            if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
            {
                var userIdClaim = User.FindFirst("userId")?.Value;
                if (int.TryParse(userIdClaim, out var userId))
                {
                    var userAlmacen = await _context.Usuarios
                        .Where(u => u.IdUsuario == userId)
                        .Select(u => u.IdPersonalNavigation != null ? (int?)u.IdPersonalNavigation.IdAlmacen : null)
                        .FirstOrDefaultAsync();

                    if (!userAlmacen.HasValue) return Ok(new List<VentaConsultaDTO>());
                    query = query.Where(v => v.IdAlmacen == userAlmacen.Value);

                    // Para CAJERO: filtrar automáticamente por su IdUsuario
                    query = query.Where(v => v.IdCajero == userId);
                }
                else
                {
                    return Ok(new List<VentaConsultaDTO>());
                }
            }
            else if (listaAlmacenIds != null && listaAlmacenIds.Count > 0)
            {
                // Filtro por múltiples almacenes
                query = query.Where(v => listaAlmacenIds.Contains(v.IdAlmacen));
            }
            else if (idAlmacen.HasValue && idAlmacen.Value > 0)
            {
                query = query.Where(v => v.IdAlmacen == idAlmacen.Value);
            }

            // Filtro opcional por cajero (solo para ADMINISTRADOR)
            if (string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase) && idUsuario.HasValue && idUsuario.Value > 0)
            {
                query = query.Where(v => v.IdCajero == idUsuario.Value);
            }

            // Filtro por tipo de documento (múltiple o simple)
            if (listaTipoDocIds != null && listaTipoDocIds.Count > 0)
            {
                query = query.Where(v => listaTipoDocIds.Contains(v.IdTipoDocumento));
            }
            else
            {
                var tipo = tipoDoc ?? idTipoDocAlias;
                if (tipo.HasValue)
                    query = query.Where(v => v.IdTipoDocumento == tipo.Value);
            }

            // Filtro por documento del cliente (DNI/RUC)
            if (!string.IsNullOrWhiteSpace(dniruc))
                query = query.Where(v => v.Dniruc != null && v.Dniruc.Contains(dniruc));

            var ventas = await query
                .Select(v => new VentaConsultaDTO
                {
                    IdComprobante = v.IdComprobante,
                    IdTipoDocumento = v.IdTipoDocumento,
                    TipoDocumento = v.IdTipoDocumento == 1 ? "BOLETA" :
                                    v.IdTipoDocumento == 2 ? "FACTURA" :
                                    v.IdTipoDocumento == 5 ? "BOLETA M" :
                                    v.IdTipoDocumento == 6 ? "FACTURA M" :
                                    v.IdTipoDocumento == 4 ? "TICKET" : "OTRO",
                    Serie = v.Serie,
                    Numero = v.Numero,
                    Fecha = v.Fecha,
                    DocumentoCliente = v.Dniruc ?? string.Empty,
                    NombreCliente = v.Nombre,
                    Total = v.Total,
                    Estado = v.Estado
                })
                .ToListAsync();

            var ids = ventas.Select(v => v.IdComprobante).ToList();
            if (ids.Count > 0)
            {
                var montos = await _context.ComprobanteDeVentaCabeceras
                    .Where(c => ids.Contains(c.IdComprobante))
                    .Select(c => new { c.IdComprobante, c.SubTotal, c.Igv, c.GeneroNc, c.ExcluirDeEstadisticas })
                    .ToDictionaryAsync(c => c.IdComprobante);

                foreach (var v in ventas)
                {
                    if (montos.TryGetValue(v.IdComprobante, out var m))
                    {
                        v.SubTotal = m.SubTotal;
                        v.Igv = m.Igv;
                        v.GeneroNC = string.IsNullOrWhiteSpace(m.GeneroNc) ? null : m.GeneroNc;
                        v.ExcluirDeEstadisticas = m.ExcluirDeEstadisticas;
                    }
                }

                // Obtener información de vendedoras
                var vendedoresInfo = await (from c in _context.ComprobanteDeVentaCabeceras
                                           join p in _context.Personals on c.IdVendedor equals p.IdPersonal into vendedorJoin
                                           from vendedor in vendedorJoin.DefaultIfEmpty()
                                           where ids.Contains(c.IdComprobante)
                                           select new { 
                                               c.IdComprobante, 
                                               NombreVendedor = vendedor != null ? 
                                                   ((vendedor.Nombres ?? "") + " " + (vendedor.Apellidos ?? "")).Trim() : null
                                           })
                                           .ToDictionaryAsync(x => x.IdComprobante);

                foreach (var v in ventas)
                {
                    if (vendedoresInfo.TryGetValue(v.IdComprobante, out var vendedorInfo))
                    {
                        v.NombreVendedor = vendedorInfo.NombreVendedor;
                    }
                }
            }

            // Agrupar formas de pago
            if (ids.Count > 0)
            {
                var pagosList = await (from p in _context.VDetallePagoVenta1s
                                       join tp in _context.TipoPagoVenta on p.IdTipoPagoVenta equals tp.IdTipoPagoVenta
                                       where ids.Contains(p.IdComprobante)
                                       select new DetallePagoDTO
                                       {
                                           IdDetallePagoVenta = p.IdDetallePagoVenta,
                                           IdComprobante = p.IdComprobante,
                                           IdTipoPagoVenta = p.IdTipoPagoVenta,
                                           Soles = p.Soles,
                                           Dolares = p.Dolares,
                                           Datos = p.Datos,
                                           Vuelto = p.Vuelto,
                                           PorcentajeTarjetaSoles = p.PorcentajeTarjetaSoles,
                                           PorcentajeTarjetaDolares = p.PorcentajeTarjetaDolares,
                                           FormaPago = tp.Descripcion,
                                           Monto = p.Soles > 0 ? p.Soles : p.Dolares,
                                           CodigoVerificacion = p.Datos,
                                           Tipo = tp.Tipo
                                       }).ToListAsync();

                var pagosAgrupados = pagosList
                    .GroupBy(p => p.IdComprobante)
                    .ToDictionary(g => g.Key, g => g.ToList());

                foreach (var v in ventas)
                {
                    if (pagosAgrupados.TryGetValue(v.IdComprobante, out var pagos))
                    {
                        v.FormaPago = string.Join(", ", pagos.Select(p => p.FormaPago));
                        v.Pagos = pagos;
                    }
                }
            }

            // Estado SUNAT de los comprobantes (solo filas de venta, no NC)
            if (ids.Count > 0)
            {
                var estadosSunat = await _context.Comprobantes
                    .Where(c => ids.Contains(c.IdComprobante) && !c.EsNota)
                    .Select(c => new { c.IdComprobante, c.EnviadoSunat, c.Estado, c.RespuestaSunat })
                    .ToDictionaryAsync(c => c.IdComprobante, c => c);

                foreach (var v in ventas)
                {
                    if (estadosSunat.TryGetValue(v.IdComprobante, out var est))
                    {
                        v.DescripcionSunat = est.RespuestaSunat;
                        if (est.EnviadoSunat.HasValue && est.EnviadoSunat.Value)
                            v.EstadoSunat = est.Estado ? "ACEPTADO" : "RECHAZADO";
                        else if (!string.IsNullOrWhiteSpace(est.RespuestaSunat))
                            v.EstadoSunat = "RECHAZADO";
                        else
                            v.EstadoSunat = "PENDIENTE";
                    }
                    else
                    {
                        v.EstadoSunat = "PENDIENTE";
                        v.DescripcionSunat = null;
                    }
                }
            }

            return Ok(ventas);
        }

        /// <summary>
        /// Busca un comprobante por Serie y Número sin restricción de fecha
        /// </summary>
        [HttpGet("buscar-serie-numero")]
        [Authorize]
        public async Task<IActionResult> BuscarPorSerieNumero(
            [FromQuery] string serie,
            [FromQuery] int numero)
        {
            if (string.IsNullOrWhiteSpace(serie))
                return BadRequest("La serie es requerida");
            
            // Normalizar serie (remover prefijo B o F si existe)
            var serieNormalizada = serie.TrimStart('B', 'b', 'F', 'f');
            
            var query = _context.VVenta1s.Where(v => v.Serie == serieNormalizada && v.Numero == numero);
            
            // Aplicar filtros de seguridad según cargo
            var cargo = User.FindFirst("Cargo")?.Value ?? string.Empty;
            if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
            {
                var userIdClaim = User.FindFirst("userId")?.Value;
                if (int.TryParse(userIdClaim, out var userId))
                {
                    var userAlmacen = await _context.Usuarios
                        .Where(u => u.IdUsuario == userId)
                        .Select(u => u.IdPersonalNavigation != null ? (int?)u.IdPersonalNavigation.IdAlmacen : null)
                        .FirstOrDefaultAsync();
                    
                    if (!userAlmacen.HasValue) return Ok(new List<VentaConsultaDTO>());
                    query = query.Where(v => v.IdAlmacen == userAlmacen.Value);
                }
                else
                {
                    return Ok(new List<VentaConsultaDTO>());
                }
            }
            
            var ventas = await query
                .Select(v => new VentaConsultaDTO
                {
                    IdComprobante = v.IdComprobante,
                    IdTipoDocumento = v.IdTipoDocumento,
                    TipoDocumento = v.IdTipoDocumento == 1 ? "BOLETA" :
                                    v.IdTipoDocumento == 2 ? "FACTURA" :
                                    v.IdTipoDocumento == 5 ? "BOLETA M" :
                                    v.IdTipoDocumento == 6 ? "FACTURA M" :
                                    v.IdTipoDocumento == 4 ? "TICKET" : "OTRO",
                    Serie = v.Serie,
                    Numero = v.Numero,
                    Fecha = v.Fecha,
                    DocumentoCliente = v.Dniruc ?? string.Empty,
                    NombreCliente = v.Nombre,
                    Total = v.Total,
                    Estado = v.Estado
                })
                .ToListAsync();
            
            // Enriquecer con datos adicionales si se encontró
            if (ventas.Any())
            {
                var ids = ventas.Select(v => v.IdComprobante).ToList();
                
                var montos = await _context.ComprobanteDeVentaCabeceras
                    .Where(c => ids.Contains(c.IdComprobante))
                    .Select(c => new { c.IdComprobante, c.SubTotal, c.Igv, c.GeneroNc, c.ExcluirDeEstadisticas })
                    .ToDictionaryAsync(c => c.IdComprobante);
                
                foreach (var v in ventas)
                {
                    if (montos.TryGetValue(v.IdComprobante, out var m))
                    {
                        v.SubTotal = m.SubTotal;
                        v.Igv = m.Igv;
                        v.GeneroNC = string.IsNullOrWhiteSpace(m.GeneroNc) ? null : m.GeneroNc;
                        v.ExcluirDeEstadisticas = m.ExcluirDeEstadisticas;
                    }
                }
                
                // Obtener información de vendedoras
                var vendedoresInfo = await (from c in _context.ComprobanteDeVentaCabeceras
                                           join p in _context.Personals on c.IdVendedor equals p.IdPersonal into vendedorJoin
                                           from vendedor in vendedorJoin.DefaultIfEmpty()
                                           where ids.Contains(c.IdComprobante)
                                           select new { 
                                               c.IdComprobante, 
                                               NombreVendedor = vendedor != null ? 
                                                   ((vendedor.Nombres ?? "") + " " + (vendedor.Apellidos ?? "")).Trim() : null
                                           })
                                           .ToDictionaryAsync(x => x.IdComprobante);

                foreach (var v in ventas)
                {
                    if (vendedoresInfo.TryGetValue(v.IdComprobante, out var vendedorInfo))
                    {
                        v.NombreVendedor = vendedorInfo.NombreVendedor;
                    }
                }
                
                // Agrupar formas de pago
                var pagosList = await (from p in _context.VDetallePagoVenta1s
                                       join tp in _context.TipoPagoVenta on p.IdTipoPagoVenta equals tp.IdTipoPagoVenta
                                       where ids.Contains(p.IdComprobante)
                                       select new DetallePagoDTO
                                       {
                                           IdDetallePagoVenta = p.IdDetallePagoVenta,
                                           IdComprobante = p.IdComprobante,
                                           IdTipoPagoVenta = p.IdTipoPagoVenta,
                                           Soles = p.Soles,
                                           Dolares = p.Dolares,
                                           Datos = p.Datos,
                                           Vuelto = p.Vuelto,
                                           PorcentajeTarjetaSoles = p.PorcentajeTarjetaSoles,
                                           PorcentajeTarjetaDolares = p.PorcentajeTarjetaDolares,
                                           FormaPago = tp.Descripcion,
                                           Monto = p.Soles > 0 ? p.Soles : p.Dolares,
                                           CodigoVerificacion = p.Datos,
                                           Tipo = tp.Tipo
                                       }).ToListAsync();

                var pagosAgrupados = pagosList
                    .GroupBy(p => p.IdComprobante)
                    .ToDictionary(g => g.Key, g => g.ToList());

                foreach (var v in ventas)
                {
                    if (pagosAgrupados.TryGetValue(v.IdComprobante, out var pagos))
                    {
                        v.FormaPago = string.Join(", ", pagos.Select(p => p.FormaPago));
                        v.Pagos = pagos;
                    }
                }
                
                // Estado SUNAT de los comprobantes (solo filas de venta, no NC)
                var estadosSunat = await _context.Comprobantes
                    .Where(c => ids.Contains(c.IdComprobante) && !c.EsNota)
                    .Select(c => new { c.IdComprobante, c.EnviadoSunat, c.Estado, c.RespuestaSunat })
                    .ToDictionaryAsync(c => c.IdComprobante, c => c);

                foreach (var v in ventas)
                {
                    if (estadosSunat.TryGetValue(v.IdComprobante, out var est))
                    {
                        v.DescripcionSunat = est.RespuestaSunat;
                        if (est.EnviadoSunat.HasValue && est.EnviadoSunat.Value)
                            v.EstadoSunat = est.Estado ? "ACEPTADO" : "RECHAZADO";
                        else if (!string.IsNullOrWhiteSpace(est.RespuestaSunat))
                            v.EstadoSunat = "RECHAZADO";
                        else
                            v.EstadoSunat = "PENDIENTE";
                    }
                    else
                    {
                        v.EstadoSunat = "PENDIENTE";
                        v.DescripcionSunat = null;
                    }
                }
            }
            
            return Ok(ventas);
        }

        [HttpGet("nuevo-correlativo/{idComprobante:int}")]
        [Authorize]
        public async Task<IActionResult> ObtenerNuevoCorrelativo(int idComprobante)
        {
            var cabecera = await _context.ComprobanteDeVentaCabeceras
                .FirstOrDefaultAsync(c => c.IdComprobante == idComprobante);
            if (cabecera == null)
                return NotFound();

            var comp = await _context.Comprobantes
                .FirstOrDefaultAsync(c => c.IdComprobante == idComprobante && !c.EsNota);
            
            // Aplicar la misma lógica que en ReenviarSunat para determinar si cambiará el correlativo
            bool nuncaLlegoASunat = false;
            
            if (comp == null)
            {
                nuncaLlegoASunat = true;
            }
            else if (string.IsNullOrWhiteSpace(comp.RespuestaSunat))
            {
                nuncaLlegoASunat = true;
            }
            else if (comp.RespuestaSunat.Contains("[-2]") ||
                     comp.RespuestaSunat.Contains("\"-2\"") ||
                     comp.RespuestaSunat.Contains("Error general al enviar a SUNAT") ||
                     comp.RespuestaSunat.Contains("Error de conexión"))
            {
                nuncaLlegoASunat = true;
            }
            else if (comp.EnviadoSunat == false && comp.FechaEnvio == null)
            {
                nuncaLlegoASunat = true;
            }

            var serieCorr = await _context.SerieCorrelativos
                .FirstOrDefaultAsync(s => s.IdAlmacen == cabecera.IdAlmacen &&
                                          s.IdTipoDocumentoVenta == cabecera.IdTipoDocumento &&
                                          s.Serie == cabecera.Serie);

            int numero;
            bool cambiara;
            
            if (nuncaLlegoASunat)
            {
                // Mantener el mismo número
                numero = cabecera.Numero;
                cambiara = false;
            }
            else
            {
                // Generar nuevo número
                numero = serieCorr != null ? serieCorr.Correlativo + 1 : cabecera.Numero + 1;
                cambiara = true;
            }

            return Ok(new 
            { 
                numero = numero,
                cambiara = cambiara,
                numeroActual = cabecera.Numero
            });
        }

        [HttpGet("siguiente-correlativo-disponible")]
        [Authorize]
        public async Task<IActionResult> ObtenerSiguienteCorrelativoDisponible(
            [FromQuery] string serie,
            [FromQuery] int idAlmacen,
            [FromQuery] int idTipoDocumento)
        {
            // Obtener el correlativo actual
            var serieCorr = await _context.SerieCorrelativos
                .FirstOrDefaultAsync(s => s.Serie == serie &&
                                         s.IdAlmacen == idAlmacen &&
                                         s.IdTipoDocumentoVenta == idTipoDocumento);

            int correlativoActual = serieCorr?.Correlativo ?? 0;
            int siguienteNumero = correlativoActual + 1;

            // Verificar si el número ya está en uso SOLO para el mismo tipo de documento.
            // Factura y boleta pueden compartir el texto de serie (ej. 074 → F074/B074)
            // y deben llevar correlativos independientes.
            bool numeroEnUso = await _context.ComprobanteDeVentaCabeceras
                .AnyAsync(c => c.IdAlmacen == idAlmacen &&
                              c.IdTipoDocumento == idTipoDocumento &&
                              c.Serie == serie &&
                              c.Numero == siguienteNumero &&
                              c.Estado != "A"); // Excluir anuladas

            // Si está en uso, buscar el siguiente disponible
            while (numeroEnUso)
            {
                siguienteNumero++;
                numeroEnUso = await _context.ComprobanteDeVentaCabeceras
                    .AnyAsync(c => c.IdAlmacen == idAlmacen &&
                                  c.IdTipoDocumento == idTipoDocumento &&
                                  c.Serie == serie &&
                                  c.Numero == siguienteNumero &&
                                  c.Estado != "A");
            }

            return Ok(siguienteNumero);
        }

        [HttpGet("resumen")]
        [Authorize]
        public async Task<IActionResult> ObtenerResumen([FromQuery] int idAlmacen, [FromQuery] int idUsuario)
        {
            var fechaHoy = DateOnly.FromDateTime(DateTime.Today);

            var resumen = new ResumenDiarioDTO();

            var pagos = await (
                from c in _context.ComprobanteDeVentaCabeceras
                join p in _context.VDetallePagoVenta1s on c.IdComprobante equals p.IdComprobante
                where DateOnly.FromDateTime(c.Fecha) == fechaHoy
                      && c.IdAlmacen == idAlmacen
                      && c.IdCajero == idUsuario
                      && !c.ExcluirDeEstadisticas
                      && (c.Estado != "A" || c.GeneroNc != null)
                select new { p.Descripcion, p.Soles, p.Vuelto }
            ).ToListAsync();

            foreach (var p in pagos)
            {
                var descripcion = (p.Descripcion ?? string.Empty)
                    .Split(' ')[0]
                    .ToLowerInvariant();
                var monto = p.Soles;
                var vuelto = p.Vuelto ?? 0m;

                switch (descripcion)
                {
                    case "efectivo":
                        if (monto > 0)
                            resumen.Efectivo += monto - vuelto;
                        break;
                    case "tarjeta":
                    case "online":
                        if (monto > 0)
                            resumen.Tarjeta += monto;
                        break;
                    case "n.c":
                    case "n.c.":
                        if (monto > 0)
                            resumen.NotaCredito += monto;
                        break;
                }
            }

            var cierres = await _context.VCierreEnLinea1s
                .Where(c => c.Fecha == fechaHoy && c.IdAlmacen == idAlmacen && c.IdUsuario == idUsuario)
                .ToListAsync();

            foreach (var c in cierres)
            {
                switch (c.Categoria)
                {
                    case "Saldo Inicial": resumen.SaldoInicial = c.Monto ?? 0; break;
                    case "I": resumen.Ingresos = c.Monto ?? 0; break;
                    case "E": resumen.Egresos = c.Monto ?? 0; break;
                }
            }

            return Ok(resumen);
        }

        [HttpGet("nc-emitidas-total")]
        [Authorize]
        public async Task<IActionResult> ObtenerTotalNcEmitidas(
            [FromQuery] DateTime? desde,
            [FromQuery] DateTime? hasta,
            [FromQuery] int? idAlmacen,
            [FromQuery] int? idUsuario)
        {
            var inicio = (desde?.Date) ?? DateTime.Today;
            var finExcl = ((hasta?.Date) ?? inicio).AddDays(1);

            var query = _context.NotaDeCreditoCabeceras
                .AsNoTracking()
                .Where(n => n.FechaHoraRegistro >= inicio && n.FechaHoraRegistro < finExcl);

            var cargo = User.FindFirst("Cargo")?.Value ?? string.Empty;
            if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
            {
                var userIdClaim = User.FindFirst("userId")?.Value;
                if (!int.TryParse(userIdClaim, out var userId))
                    return Ok(0m);

                var userAlmacen = await _context.Usuarios
                    .Where(u => u.IdUsuario == userId)
                    .Select(u => u.IdPersonalNavigation != null ? (int?)u.IdPersonalNavigation.IdAlmacen : null)
                    .FirstOrDefaultAsync();

                if (!userAlmacen.HasValue)
                    return Ok(0m);

                query = query.Where(n => n.IdAlmacen == userAlmacen.Value && n.IdUsuario == userId);
            }
            else
            {
                if (idAlmacen.HasValue && idAlmacen.Value > 0)
                    query = query.Where(n => n.IdAlmacen == idAlmacen.Value);

                if (idUsuario.HasValue && idUsuario.Value > 0)
                    query = query.Where(n => n.IdUsuario == idUsuario.Value);
            }

            var total = await query.SumAsync(n => n.Total);
            return Ok(total);
        }

        [HttpGet("ventas-almacenes-dia")]
        public async Task<IActionResult> ObtenerVentasAlmacenesDia([FromQuery] string fecha, [FromQuery] int? idAlmacen = null)
        {
            if (!DateOnly.TryParse(fecha, out var fechaDia))
                return BadRequest("Fecha inválida");

            var inicio = fechaDia.ToDateTime(TimeOnly.MinValue);
            var fin = fechaDia.ToDateTime(new TimeOnly(23, 59, 59));
            var almacenesActivos = await ObtenerIdsAlmacenesActivosAsync();

            var ventasQuery = _context.VCierreVentaDiaria1s
                .AsNoTracking()
                .Where(v => v.Fecha >= inicio && v.Fecha <= fin);

            // Si se especifica un almacén, se limita el cálculo a ese almacén
            // (evita exponer datos de otros almacenes a usuarios no administradores).
            if (idAlmacen.HasValue)
                ventasQuery = ventasQuery.Where(v => v.IdAlmacen == idAlmacen.Value);

            ventasQuery = from v in ventasQuery
                          join c in _context.ComprobanteDeVentaCabeceras
                              on new { v.IdAlmacen, v.Serie, v.Numero, IdCajero = v.IdCajero, Total = v.Total }
                              equals new { c.IdAlmacen, c.Serie, c.Numero, IdCajero = c.IdCajero, Total = c.Total }
                          where c.Fecha >= inicio && c.Fecha <= fin
                                && !(c.Estado == "A" &&
                                     (string.IsNullOrEmpty(c.GeneroNc) || c.ExcluirDeEstadisticas) &&
                                     c.FechaHoraUsuarioAnula.HasValue &&
                                     c.FechaHoraUsuarioAnula.Value >= inicio &&
                                     c.FechaHoraUsuarioAnula.Value <= fin)
                          select v;

            var ventas = CajaVentasDiariasService.DistinctVentasDiarias(await ventasQuery.ToListAsync())
                .Where(v => almacenesActivos.Contains(v.IdAlmacen))
                .ToList();

            var totalesPorAlmacen = new Dictionary<int, (decimal efectivo, decimal tarjeta)>();

            foreach (var venta in ventas)
            {
                if (!totalesPorAlmacen.ContainsKey(venta.IdAlmacen))
                {
                    totalesPorAlmacen[venta.IdAlmacen] = (0m, 0m);
                }

                var (efectivo, tarjeta) = totalesPorAlmacen[venta.IdAlmacen];

                var descripcion = (venta.Descripcion ?? string.Empty).Split(' ');
                var tipo = descripcion.Length > 0 ? descripcion[0] : string.Empty;

                switch (tipo)
                {
                    case "Efectivo":
                        efectivo += venta.Soles - (venta.Vuelto ?? 0m);
                        break;
                    case "Tarjeta":
                    case "Online":
                        tarjeta += venta.Soles;
                        break;
                    case "N.C.":
                        // Las notas de crédito no se contabilizan en la venta del día
                        break;
                }

                totalesPorAlmacen[venta.IdAlmacen] = (efectivo, tarjeta);
            }

            var idsAlmacenes = totalesPorAlmacen.Keys.ToList();

            var nombresAlmacen = await _context.Almacens
                .Where(a => idsAlmacenes.Contains(a.IdAlmacen))
                .Select(a => new { a.IdAlmacen, a.Nombre })
                .ToDictionaryAsync(a => a.IdAlmacen, a => a.Nombre);

            var resultado = totalesPorAlmacen
                .Select(kvp => new VentaDiariaAlmacenDTO
                {
                    IdAlmacen = kvp.Key,
                    NombreAlmacen = nombresAlmacen.TryGetValue(kvp.Key, out var nombre) ? nombre : string.Empty,
                    Total = kvp.Value.efectivo + kvp.Value.tarjeta
                })
                .OrderBy(r => r.NombreAlmacen)
                .ToList();

            return Ok(resultado);
        }


        [HttpPost]
        [Authorize]
        public async Task<IActionResult> RegistrarVenta([FromBody] VentaRegistroDTO ventaRegistro)
        {
            if (ventaRegistro?.Cabecera == null || ventaRegistro.TipoDocumento == null || ventaRegistro.TipoDocumento.IdTipoDocumentoVenta == 0)
                return BadRequest("Falta seleccionar un tipo de documento válido.");

            // Validar que haya al menos una forma de pago
            if (ventaRegistro.Pagos == null || !ventaRegistro.Pagos.Any())
                return BadRequest("Debe haber al menos una forma de pago para registrar la venta.");

            // Validar que todos los pagos tengan un IdTipoPagoVenta válido
            if (ventaRegistro.Pagos.Any(p => p.IdTipoPagoVenta <= 0))
                return BadRequest("Todas las formas de pago deben tener un tipo válido.");

            // Verificar que exista una apertura de caja para el día actual en el almacén indicado
            var fechaActual = DateOnly.FromDateTime(DateTime.Today);
            var idAlmacen = ventaRegistro.Cabecera.IdAlmacen;
            var idCajero = ventaRegistro.Cabecera.IdCajero;
            Console.WriteLine($"Verificando apertura: almacen={idAlmacen}, cajero={idCajero}, fecha={fechaActual}");
            var cajaAbierta = await _context.AperturaCierreCajas
                .AnyAsync(a => a.IdAlmacen == idAlmacen && a.IdUsuario == idCajero && a.Fecha == fechaActual && a.Estado == "A");

            if (!cajaAbierta)
                return BadRequest("No se puede registrar la venta porque la caja no está aperturada.");

            // Verificar stock disponible por artículo (IdVarianteUtil.ResolverStockLineaVentaAsync)
            foreach (var d in ventaRegistro.Detalles)
            {
                var resuelto = await IdVarianteUtil.ResolverStockLineaVentaAsync(
                    _context.StockAlmacens, idAlmacen, d.CodigoItem, d.IdVariante, d.Cantidad);

                if (resuelto == null)
                {
                    return BadRequest($"Stock insuficiente para el artículo {d.DescripcionItem}");
                }
            }

            // Iniciar transacción para asegurar atomicidad: todo o nada
            // Si cualquier paso falla, se hace rollback completo y no se guarda nada
            using var transaction = await _context.Database.BeginTransactionAsync();

            var nuevoNumero = await ObtenerNuevoNumeroSerieAsync(
                ventaRegistro.Cabecera.Serie,
                idAlmacen,
                ventaRegistro.TipoDocumento.IdTipoDocumentoVenta);

            // Obtener el objeto SerieCorrelativo para incrementarlo después de guardar exitosamente
            var serieCorrelativo = await _context.SerieCorrelativos
                .FirstOrDefaultAsync(s => s.Serie == ventaRegistro.Cabecera.Serie &&
                                          s.IdAlmacen == idAlmacen &&
                                          s.IdTipoDocumentoVenta == ventaRegistro.TipoDocumento.IdTipoDocumentoVenta);

            try
            {
                Cliente? cliente = null;
                var documentoCliente = ventaRegistro.Cabecera.DocumentoCliente;
                if (!string.IsNullOrWhiteSpace(documentoCliente))
                {
                    cliente = await _context.Clientes.FirstOrDefaultAsync(c => c.Dniruc == documentoCliente);
                    if (cliente == null)
                    {
                        cliente = new Cliente
                        {
                            TipoDocumento = documentoCliente.Length == 11 ? "RUC" : "DNI",
                            Dniruc = documentoCliente,
                            Nombre = ventaRegistro.Cabecera.NombreCliente,
                            Direccion = ventaRegistro.Cabecera.DireccionCliente,
                            Estado = true
                        };
                        _context.Clientes.Add(cliente);
                        await _context.SaveChangesAsync();
                    }
                }

                var monedaKey = $"MonedaAlmacen_{idAlmacen}";
                var monedaConfig = await _context.Configuracions.FirstOrDefaultAsync(c => c.Configuracion1 == monedaKey);
                var monedaAlmacen = monedaConfig?.Valor ?? "PEN";

                var tipoCambio = 1m;
                if (monedaAlmacen == "USD")
                {
                    var hoy = DateOnly.FromDateTime(DateTime.Today);
                    var tc = await _context.TipoDeCambios.FirstOrDefaultAsync(t => t.Fecha == hoy);
                    tipoCambio = tc?.Venta ?? 1m;
                }

                // Validar duplicado solo dentro del mismo tipo de documento
                // (F074-N y B074-N son comprobantes distintos ante SUNAT)
                var comprobanteExistente = await _context.ComprobanteDeVentaCabeceras
                    .AnyAsync(c => c.IdAlmacen == idAlmacen &&
                                   c.IdTipoDocumento == ventaRegistro.TipoDocumento.IdTipoDocumentoVenta &&
                                   c.Serie == ventaRegistro.Cabecera.Serie &&
                                   c.Numero == nuevoNumero &&
                                   c.Estado != "A"); // Excluir anulados

                if (comprobanteExistente)
                {
                    await transaction.RollbackAsync();
                    return BadRequest($"Ya existe un comprobante con la serie {ventaRegistro.Cabecera.Serie} y número {nuevoNumero} en este almacén.");
                }

                // Insertar cabecera
                var cabecera = new ComprobanteDeVentaCabecera
                {
                    IdTipoDocumento = ventaRegistro.TipoDocumento.IdTipoDocumentoVenta,
                    Serie = ventaRegistro.Cabecera.Serie,
                    Numero = nuevoNumero,
                    Fecha = DateTime.Now,
                    IdCliente = cliente?.IdCliente,
                    Nombre = ventaRegistro.Cabecera.NombreCliente,
                    Dniruc = ventaRegistro.Cabecera.DocumentoCliente,
                    Direccion = ventaRegistro.Cabecera.DireccionCliente,
                    TipoCambio = tipoCambio,
                    SubTotal = ventaRegistro.Cabecera.SubTotal,
                    Igv = ventaRegistro.Cabecera.Igv,
                    Total = ventaRegistro.Cabecera.Total,
                    Redondeo = 0,
                    Apagar = ventaRegistro.Cabecera.APagar,
                    IdVendedor = ventaRegistro.Cabecera.IdVendedor,
                    IdCajero = ventaRegistro.Cabecera.IdCajero ?? 0,
                    IdAlmacen = idAlmacen,
                    Estado = "E",
                    FechaHoraRegistro = DateTime.Now,
                };

                _context.ComprobanteDeVentaCabeceras.Add(cabecera);
                await _context.SaveChangesAsync();  // Para generar el ID de la cabecera

                // Insertar detalles, actualizar stock y registrar en Kardex
                foreach (var detalle in ventaRegistro.Detalles)
                {
                    var resuelto = await IdVarianteUtil.ResolverStockLineaVentaAsync(
                        _context.StockAlmacens, idAlmacen, detalle.CodigoItem, detalle.IdVariante, detalle.Cantidad);
                    if (resuelto == null)
                    {
                        await transaction.RollbackAsync();
                        return BadRequest($"Stock insuficiente para el artículo {detalle.DescripcionItem}");
                    }

                    var (stock, nvDet) = resuelto.Value;

                    var nuevoDetalle = new ComprobanteDeVentaDetalle
                    {

                        IdComprobante = cabecera.IdComprobante,
                        Item = detalle.Item,
                        IdArticulo = detalle.CodigoItem,
                        IdVariante = nvDet,
                        Descripcion = detalle.DescripcionItem,
                        UnidadMedida = "NIU", // Por ahora fijo
                        Cantidad = (int)detalle.Cantidad,
                        Precio = detalle.PrecioUnitario,
                        PorcentajeDescuento = detalle.PorcentajeDescuento,
                        Total = detalle.Total
                    };

                    _context.ComprobanteDeVentaDetalles.Add(nuevoDetalle);

                    var saldoInicial = stock.Stock;
                    stock.Stock -= (int)detalle.Cantidad;
                    var saldoFinal = stock.Stock;

                    var valor = detalle.PrecioUnitario * (1 - detalle.PorcentajeDescuento);

                    _context.Kardices.Add(new Kardex
                    {
                        IdAlmacen = idAlmacen,
                        IdArticulo = detalle.CodigoItem,
                        IdVariante = nvDet,
                        TipoMovimiento = "E",
                        Fecha = DateTime.Now,
                        SaldoInicial = saldoInicial,
                        Cantidad = (int)detalle.Cantidad,
                        SaldoFinal = saldoFinal,
                        Valor = valor,
                        Origen = $"Venta: {cabecera.Serie}-{cabecera.Numero}",
                        NoKardexGeneral = false
                    });
                }

                // Insertar pagos
                foreach (var pago in ventaRegistro.Pagos)
                {
                    var nuevoPago = new DetallePagoVentum
                    {
                        IdComprobante = cabecera.IdComprobante,
                        IdTipoPagoVenta = pago.IdTipoPagoVenta,
                        Soles = pago.Soles,
                        Dolares = pago.Dolares, // De momento
                        Vuelto = pago.Vuelto,
                        Datos = pago.Datos
                    };

                    _context.DetallePagoVenta.Add(nuevoPago);

                    if (pago.IdTipoPagoVenta == 8 && !string.IsNullOrWhiteSpace(pago.Datos))
                    {
                        var partes = pago.Datos.Split('-', StringSplitOptions.RemoveEmptyEntries);
                        if (partes.Length == 2 && int.TryParse(partes[1], out var numNc))
                        {
                            var serieNc = partes[0];
                            var nota = await _context.NotaDeCreditoCabeceras.FirstOrDefaultAsync(n => n.Serie == serieNc && n.Numero == numNc);
                            if (nota != null)
                                nota.Empleada = true;
                        }
                    }
                }

                // Registrar stub FE solo para documentos que se declaran ante SUNAT (no TICKET)
                if (cabecera.IdTipoDocumento != 4)
                {
                    var compFe = new Comprobante
                    {
                        IdComprobante = cabecera.IdComprobante,
                        Hash = string.Empty,
                        EnviadoSunat = false,
                        Estado = false,
                        EsNota = false
                    };
                    _context.Comprobantes.Add(compFe);
                }

                await _context.SaveChangesAsync(); // Guardar detalles, pagos y estado SUNAT

                // Incrementar correlativo solo después de que todo se guardó exitosamente
                if (serieCorrelativo != null)
                {
                    // Asegurar que el correlativo esté al menos en el número usado
                    if (serieCorrelativo.Correlativo < nuevoNumero)
                    {
                        serieCorrelativo.Correlativo = nuevoNumero;
                    }
                    else
                    {
                        // Si ya está igual o mayor, incrementar para la próxima venta
                        serieCorrelativo.Correlativo++;
                    }
                    await _context.SaveChangesAsync();
                }

                // Confirmar la transacción: solo aquí se garantiza que todo se guardó en BD
                // Si llegamos aquí sin excepciones, la venta está completamente registrada
                await transaction.CommitAsync();

                // Retornar respuesta exitosa con los datos de la venta registrada
                // El frontend usará IdComprobante para validar antes de imprimir
                return Ok(new VentaResponseDTO
                {
                    Numero = cabecera.Numero,
                    IdComprobante = cabecera.IdComprobante,
                    PendienteSunat = true
                });
                /*return Ok(new
                {
                    success = true,
                    numero = nuevoNumero
                });*/

            }
            catch (Exception ex)
            {
                // Realizar rollback explícito de la transacción para asegurar integridad de datos
                // Esto previene que se impriman boletas cuando la venta no se guardó correctamente
                await transaction.RollbackAsync();

                // Registrar el error para diagnóstico (opcional, si tienes un logger)
                // _logger.LogError(ex, "Error al registrar venta en almacén {AlmacenId}", idAlmacen);

                return StatusCode(500, $"💥 Error general: {ex.Message}");
            }
        }

        // Métodos auxiliares

        /*
        private int MapearTipoDocumento(string tipo)
        {
            return tipo switch
            {
                "BOLETA" => 1,
                "FACTURA" => 2,
                "TICKET" => 4,
                _ => 1
            };
        }
        */
        [HttpPost("enviar-sunat")]
        [Authorize]
        public async Task<IActionResult> EnviarASUNAT([FromBody] GSCommerceAPI.Models.SUNAT.DTOs.ComprobanteCabeceraDTO cabecera)
        {
            try
            {
                // Aquí llamas a tu servicio de facturación electrónica (XML + firma + ZIP + envío SOAP)
                var resultado = await _facturacionService.EnviarComprobante(cabecera);
                if (cabecera.TipoDocumento == "TK")
                    return BadRequest("⚠️ El tipo de documento TICKET no se declara ante SUNAT.");
                if (resultado.exito)
                    return Ok("Enviado correctamente a SUNAT.");
                else
                    return BadRequest($"❌ Error: {resultado.mensaje}");
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"💥 Error: {ex.Message}");
            }
        }

        [HttpPost("enviar-resumen")]
        [Authorize]
        public async Task<IActionResult> EnviarResumenDiario([FromBody] List<GSCommerceAPI.Models.SUNAT.DTOs.ComprobanteCabeceraDTO> comprobantes)
        {
            var resultado = await _facturacionService.EnviarResumenDiario(comprobantes);
            return Ok(resultado);
        }

        [HttpGet("estado-sunat")]
        public async Task<IActionResult> ObtenerEstadosSunat([FromQuery] DateTime desde, [FromQuery] DateTime hasta)
        {
            var ini = desde.Date;
            var finExclusivo = hasta.Date.AddDays(1);

            var lista = await (
                from c in _context.ComprobanteDeVentaCabeceras
                join td in _context.TipoDocumentoVenta   // DbSet real
                    on c.IdTipoDocumento equals td.IdTipoDocumentoVenta
                join s in _context.Comprobantes.Where(x => !x.EsNota)
                    on c.IdComprobante equals s.IdComprobante into gj
                from sub in gj.DefaultIfEmpty()
                where c.Fecha >= ini && c.Fecha < finExclusivo
                      && td.IdTipoDocumentoVenta != 4      // excluir TICKET
                select new EstadoSunatDTO
                {
                    IdComprobante = c.IdComprobante,
                    TipoDocumento = td.Descripcion,         // "BOLETA", "FACTURA", "BOLETA M", "FACTURA M"
                    Serie = c.Serie,
                    Numero = c.Numero,
                    FechaEmision = c.Fecha,
                    EstadoSunat = (sub == null || sub.EnviadoSunat != true)
                        ? "PENDIENTE"
                        : (sub.Estado ? "ACEPTADO" : "RECHAZADO"),
                    DescripcionSunat = sub != null ? sub.RespuestaSunat : null
                }
            ).ToListAsync();

            return Ok(lista);
        }

        private int MapearTipoPago(string descripcion)
        {
            if (descripcion.Contains("Efectivo", StringComparison.OrdinalIgnoreCase)) return 1;
            if (descripcion.Contains("Tarjeta", StringComparison.OrdinalIgnoreCase)) return 2;
            if (descripcion.Contains("Yape", StringComparison.OrdinalIgnoreCase) ||
                descripcion.Contains("Plin", StringComparison.OrdinalIgnoreCase)) return 3;
            if (descripcion.Contains("Transferencia", StringComparison.OrdinalIgnoreCase)) return 4;
            if (descripcion.Contains("Nota", StringComparison.OrdinalIgnoreCase)) return 5;

            return 1; // Por defecto Efectivo
        }

        [HttpGet("reporte-vendedor")]
        public async Task<IActionResult> ReportePorVendedor([FromQuery] DateTime? desde, [FromQuery] DateTime? hasta, [FromQuery] int? idAlmacen = null)
        {
            var fechaInicio = desde ?? DateTime.Today;
            var fechaFin = hasta ?? DateTime.Today;
            var almacenesActivos = await ObtenerIdsAlmacenesActivosAsync();

            var query = from c in _context.ComprobanteDeVentaCabeceras
                        join p in _context.Personals on c.IdVendedor equals p.IdPersonal into gj
                        from p in gj.DefaultIfEmpty()
                        where c.Fecha.Date >= fechaInicio.Date && c.Fecha.Date <= fechaFin.Date
                              && c.Estado == "E"
                              && almacenesActivos.Contains(c.IdAlmacen)
                              && (idAlmacen == null || c.IdAlmacen == idAlmacen)
                        select new { c, p };

            var reporte = await query
                .GroupBy(x => new { x.p.Nombres, x.p.Apellidos })
                .Select(g => new ReporteVentasVendedorDTO
                {
                    NombreVendedor = ((g.Key.Nombres ?? "") + " " + (g.Key.Apellidos ?? "")).Trim(),
                    TotalVentas = g.Count(),
                    TotalClientes = g.Select(x => x.c.Dniruc).Distinct().Count(),
                    MontoTotal = g.Sum(x => x.c.Total)
                })
                .ToListAsync();

            return Ok(reporte);
        }


        [HttpGet("reporte-articulo")]
        public async Task<IActionResult> ObtenerReportePorArticulo([FromQuery] string idArticulo, [FromQuery] int mes, [FromQuery] int anio)
        {
            var articulo = await _context.Articulos.FindAsync(idArticulo);

            if (articulo == null)
                return NotFound("Artículo no encontrado.");

            var detallePorAlmacen = await _context.Almacens
                .Where(a => a.Estado)
                .Select(a => new DetalleArticuloPorAlmacenDTO
                {
                    NombreAlmacen = a.Nombre,
                    Ingreso = _context.MovimientosDetalles
                                .Where(m => m.IdArticulo == idArticulo && m.IdMovimientoNavigation.Tipo == "INGRESO" && m.IdMovimientoNavigation.IdAlmacen == a.IdAlmacen && m.IdMovimientoNavigation.Fecha!.Value.Month == mes && m.IdMovimientoNavigation.Fecha!.Value.Year == anio)
                                .Sum(m => (int?)m.Cantidad) ?? 0,
                    Venta = _context.ComprobanteDeVentaDetalles
                                .Where(d => d.IdArticulo == idArticulo && d.IdComprobanteNavigation.IdAlmacen == a.IdAlmacen && d.IdComprobanteNavigation.Fecha.Month == mes && d.IdComprobanteNavigation.Fecha.Year == anio)
                                .Sum(d => (int?)d.Cantidad) ?? 0,
                    Stock = _context.StockAlmacens
                                .Where(s => s.IdArticulo == idArticulo && s.IdAlmacen == a.IdAlmacen)
                                .Sum(s => (int?)s.Stock) ?? 0
                }).ToListAsync();

            // Calcular porcentaje
            decimal totalVentas = detallePorAlmacen.Sum(d => d.Venta);
            foreach (var d in detallePorAlmacen)
            {
                d.PorcentajeVenta = totalVentas == 0 ? 0 : (d.Venta / totalVentas) * 100;
            }

            var almacenesActivosIds = await _context.Almacens
                .AsNoTracking()
                .Where(a => a.Estado)
                .Select(a => a.IdAlmacen)
                .ToListAsync();

            var totalVentasMensual = await _context.ComprobanteDeVentaDetalles
                .Where(d => d.IdArticulo == idArticulo &&
                            d.IdComprobanteNavigation.Fecha.Month == mes &&
                            d.IdComprobanteNavigation.Fecha.Year == anio &&
                            almacenesActivosIds.Contains(d.IdComprobanteNavigation.IdAlmacen))
                .GroupBy(d => d.IdComprobanteNavigation.IdAlmacen)
                .Select(g => new ResumenVentasMensualDTO
                {
                    NombreAlmacen = _context.Almacens
                        .Where(a => a.IdAlmacen == g.Key)
                        .Select(a => a.Nombre)
                        .FirstOrDefault(),
                    MontoTotal = g.Sum(x => x.Total)
                }).ToListAsync();


            var reporte = new ReporteArticuloDTO
            {
                IdArticulo = int.Parse(idArticulo),
                Descripcion = articulo.Descripcion,
                DetallePorAlmacen = detallePorAlmacen,
                TotalVentasMensual = totalVentasMensual
            };

            return Ok(reporte);
        }

        private async Task<int> ObtenerNuevoNumeroSerieAsync(string serie, int idAlmacen, int idTipoDocumento)
        {
            var correlativo = await _context.SerieCorrelativos
                .Where(s => s.Serie == serie && s.IdAlmacen == idAlmacen && s.IdTipoDocumentoVenta == idTipoDocumento)
                .Select(s => s.Correlativo)
                .FirstOrDefaultAsync();

            int siguienteNumero = correlativo + 1;

            // Solo considerar ocupado si el número ya existe para el MISMO tipo de documento.
            // Factura/boleta (y variantes) con el mismo texto de serie no deben desplazarse entre sí.
            bool numeroEnUso = await _context.ComprobanteDeVentaCabeceras
                .AnyAsync(c => c.IdAlmacen == idAlmacen &&
                              c.IdTipoDocumento == idTipoDocumento &&
                              c.Serie == serie &&
                              c.Numero == siguienteNumero &&
                              c.Estado != "A"); // Excluir anuladas

            // Si está en uso, buscar el siguiente disponible
            while (numeroEnUso)
            {
                siguienteNumero++;
                numeroEnUso = await _context.ComprobanteDeVentaCabeceras
                    .AnyAsync(c => c.IdAlmacen == idAlmacen &&
                                  c.IdTipoDocumento == idTipoDocumento &&
                                  c.Serie == serie &&
                                  c.Numero == siguienteNumero &&
                                  c.Estado != "A");
            }

            return siguienteNumero;
        }

        [Authorize]
        [HttpGet("reporte-ranking-vendedoras")]
        public async Task<IActionResult> ReporteRankingVendedoras([FromQuery] DateTime? fecha, [FromQuery] int? idAlmacen, [FromQuery] bool porAlmacen = false)
        {
            var cargo = User.FindFirst("Cargo")?.Value;
            var userIdClaim = User.FindFirst("userId")?.Value;
            if (cargo == "CAJERO" && int.TryParse(userIdClaim, out var userId))
            {
                idAlmacen = await _context.Usuarios
                    .Include(u => u.IdPersonalNavigation)
                    .Where(u => u.IdUsuario == userId)
                    .Select(u => u.IdPersonalNavigation.IdAlmacen)
                    .FirstOrDefaultAsync();
                porAlmacen = true;
            }

            var dia = (fecha ?? DateTime.Today).Date;
            var fechaOnly = DateOnly.FromDateTime(dia);

            var almacenesActivos = await ObtenerIdsAlmacenesActivosAsync();

            var query = from c in _context.ComprobanteDeVentaCabeceras
                        join p in _context.Personals on c.IdVendedor equals p.IdPersonal
                        where c.Fecha.Date == dia
                              && c.Estado == "E"
                              && almacenesActivos.Contains(c.IdAlmacen)
                        select new { c, p, TotalArticulos = c.ComprobanteDeVentaDetalles
                            .Where(d => !d.Descripcion.StartsWith("DESCUENTO") && !d.Descripcion.StartsWith("DSCTO") && !d.Descripcion.StartsWith("DESC"))
                            .Sum(d => (int?)d.Cantidad) ?? 0 };

            if (porAlmacen && idAlmacen.HasValue)
            {
                query = query.Where(x => x.c.IdAlmacen == idAlmacen.Value);
            }

            var rankingGrouped = await query
                .GroupBy(x => new { x.p.IdPersonal, x.p.Nombres, x.p.Apellidos, x.p.Estado, x.p.IdAlmacen })
                .Select(g => new
                {
                    IdPersonal = g.Key.IdPersonal,
                    IdAlmacen = g.Key.IdAlmacen,
                    Vendedora = (g.Key.Nombres + " " + g.Key.Apellidos).Trim(),
                    TotalVentas = g.Sum(x => x.c.Total),
                    Activo = g.Key.Estado,
                    TotalClientes = g.Select(x => x.c.Dniruc).Distinct().Count(),
                    VentasRealizadas = g.Count(),
                    ArticulosVendidos = g.Sum(x => x.TotalArticulos)
                }).ToListAsync();

            rankingGrouped = rankingGrouped
                .Where(x => !x.Vendedora.StartsWith("GSHOP", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var idsAlmacen = rankingGrouped
                .Select(x => x.IdAlmacen)
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .Distinct()
                .ToList();

            Dictionary<int, decimal> metasDict = new();
            if (idsAlmacen.Count > 0)
            {
                metasDict = await _context.AlmacenMetaVentasDiarias.AsNoTracking()
                    .Where(m => m.Fecha == fechaOnly && idsAlmacen.Contains(m.IdAlmacen))
                    .ToDictionaryAsync(m => m.IdAlmacen, m => m.MetaMontoDiario);
            }

            var ranking = rankingGrouped.Select(x =>
            {
                decimal? metaDiaria = x.IdAlmacen.HasValue && metasDict.TryGetValue(x.IdAlmacen.Value, out var md) ? md : null;
                decimal? metaPeriodo = metaDiaria;
                decimal? pctVendido = metaPeriodo is > 0
                    ? Math.Round(100m * x.TotalVentas / metaPeriodo.Value, 2, MidpointRounding.AwayFromZero)
                    : null;

                return new RankingVendedoraDTO
                {
                    IdPersonal = x.IdPersonal,
                    IdAlmacen = x.IdAlmacen,
                    Vendedora = x.Vendedora,
                    TotalVentas = x.TotalVentas,
                    Activo = x.Activo,
                    TotalClientes = x.TotalClientes,
                    VentasRealizadas = x.VentasRealizadas,
                    ArticulosVendidos = x.ArticulosVendidos,
                    MetaVentasDiarias = metaDiaria,
                    MetaVentasEnPeriodo = metaPeriodo,
                    PorcentajeVendido = pctVendido
                };
            }).OrderByDescending(x => x.TotalVentas).ToList();

            return Ok(ranking);
        }

        /// <summary>Ranking por rango de fechas sin metas ni porcentaje (consulta histórica).</summary>
        [Authorize]
        [HttpGet("reporte-ranking-vendedoras-rango")]
        public async Task<IActionResult> ReporteRankingVendedorasRango([FromQuery] DateTime? desde, [FromQuery] DateTime? hasta, [FromQuery] int? idAlmacen, [FromQuery] bool porAlmacen = false)
        {
            var cargo = User.FindFirst("Cargo")?.Value;
            var userIdClaim = User.FindFirst("userId")?.Value;
            if (cargo == "CAJERO" && int.TryParse(userIdClaim, out var userId))
            {
                idAlmacen = await _context.Usuarios
                    .Include(u => u.IdPersonalNavigation)
                    .Where(u => u.IdUsuario == userId)
                    .Select(u => u.IdPersonalNavigation.IdAlmacen)
                    .FirstOrDefaultAsync();
                porAlmacen = true;
            }

            var inicio = (desde ?? DateTime.Today).Date;
            var fin = (hasta ?? DateTime.Today).Date;
            var almacenesActivos = await ObtenerIdsAlmacenesActivosAsync();

            var query = from c in _context.ComprobanteDeVentaCabeceras
                        join p in _context.Personals on c.IdVendedor equals p.IdPersonal
                        where c.Fecha.Date >= inicio && c.Fecha.Date <= fin
                              && c.Estado == "E"
                              && almacenesActivos.Contains(c.IdAlmacen)
                        select new
                        {
                            c,
                            p,
                            TotalArticulos = c.ComprobanteDeVentaDetalles
                                .Where(d =>
                                    !d.Descripcion.StartsWith("DESC") &&
                                    !d.Descripcion.StartsWith("DSCTO") &&
                                    !d.Descripcion.StartsWith("DESCUENTO"))
                                .Sum(d => d.Cantidad)
                        };

            if (porAlmacen && idAlmacen.HasValue)
            {
                query = query.Where(x => x.c.IdAlmacen == idAlmacen.Value);
            }

            var rankingGrouped = await query
                .GroupBy(x => new { x.p.IdPersonal, x.p.Nombres, x.p.Apellidos, x.p.Estado, x.p.IdAlmacen })
                .Select(g => new
                {
                    IdPersonal = g.Key.IdPersonal,
                    IdAlmacen = g.Key.IdAlmacen,
                    Vendedora = (g.Key.Nombres + " " + g.Key.Apellidos).Trim(),
                    TotalVentas = g.Sum(x => x.c.Total),
                    Activo = g.Key.Estado,
                    TotalClientes = g.Select(x => x.c.Dniruc).Distinct().Count(),
                    VentasRealizadas = g.Count(),
                    ArticulosVendidos = g.Sum(x => x.TotalArticulos)
                }).ToListAsync();

            rankingGrouped = rankingGrouped
                .Where(x => !x.Vendedora.StartsWith("GSHOP", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var ranking = rankingGrouped.Select(x => new RankingVendedoraDTO
            {
                IdPersonal = x.IdPersonal,
                IdAlmacen = x.IdAlmacen,
                Vendedora = x.Vendedora,
                TotalVentas = x.TotalVentas,
                Activo = x.Activo,
                TotalClientes = x.TotalClientes,
                VentasRealizadas = x.VentasRealizadas,
                ArticulosVendidos = x.ArticulosVendidos,
                MetaVentasDiarias = null,
                MetaVentasEnPeriodo = null,
                PorcentajeVendido = null
            }).OrderByDescending(x => x.TotalVentas).ToList();

            return Ok(ranking);
        }

        [Authorize]
        [HttpPut("almacen-meta-ventas-diaria")]
        public async Task<IActionResult> PutAlmacenMetaVentasDiaria([FromBody] AlmacenMetaVentasDiariaUpdateDTO? body)
        {
            if (body == null || body.IdAlmacen <= 0)
            {
                return BadRequest("IdAlmacen inválido.");
            }

            if (body.MetaMontoDiario <= 0)
            {
                return BadRequest("La meta diaria (monto) debe ser mayor a 0.");
            }

            var cargo = User.FindFirst("Cargo")?.Value;
            if (string.Equals(cargo, "CAJERO", StringComparison.OrdinalIgnoreCase))
            {
                var userIdStr = User.FindFirst("userId")?.Value;
                if (!int.TryParse(userIdStr, out var uId))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, "Sesión inválida.");
                }

                var userAlmacen = await _context.Usuarios
                    .Include(u => u.IdPersonalNavigation)
                    .Where(u => u.IdUsuario == uId)
                    .Select(u => (int?)u.IdPersonalNavigation.IdAlmacen)
                    .FirstOrDefaultAsync();

                if (userAlmacen != body.IdAlmacen)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, "Solo puede editar la meta de su almacén.");
                }
            }
            else if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
            {
                return StatusCode(StatusCodes.Status403Forbidden, "No tiene permiso para editar la meta.");
            }

            var existeAlm = await _context.Almacens.AsNoTracking()
                .AnyAsync(a => a.IdAlmacen == body.IdAlmacen);
            if (!existeAlm)
            {
                return NotFound("No existe el almacén indicado.");
            }

            var fechaOnly = DateOnly.FromDateTime(body.Fecha.Date);
            var row = await _context.AlmacenMetaVentasDiarias
                .FirstOrDefaultAsync(m => m.IdAlmacen == body.IdAlmacen && m.Fecha == fechaOnly);
            if (row == null)
            {
                _context.AlmacenMetaVentasDiarias.Add(new AlmacenMetaVentasDiaria
                {
                    IdAlmacen = body.IdAlmacen,
                    Fecha = fechaOnly,
                    MetaMontoDiario = body.MetaMontoDiario
                });
            }
            else
            {
                row.MetaMontoDiario = body.MetaMontoDiario;
            }

            await _context.SaveChangesAsync();
            return Ok();
        }

        [Authorize]
        [HttpGet("reporte-top20-articulos-menos-vendidos")]
        public async Task<IActionResult> ReporteTop20ArticulosMenosVendidos(
            [FromQuery] DateTime? desde,
            [FromQuery] DateTime? hasta,
            [FromQuery] int? idAlmacen,
            [FromQuery] List<string>? lineas,
            [FromQuery] List<string>? familias,
            [FromQuery] int top = 20)
        {
            var start = (desde ?? DateTime.Today).Date;
            var end = (hasta ?? DateTime.Today).Date.AddDays(1);
            top = top <= 0 ? 20 : top;

            var cargo = User.FindFirst("Cargo")?.Value;
            var idAlmClaim = User.FindFirst("IdAlmacen")?.Value;

            int? idAlmacenForzado = null;
            if (string.Equals(cargo, "CAJERO", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(idAlmClaim, out var alm))
            {
                idAlmacenForzado = alm;
            }

            var almacenesActivos = await ObtenerIdsAlmacenesActivosAsync();

            var q = from d in _context.ComprobanteDeVentaDetalles.AsNoTracking()
                    join c in _context.ComprobanteDeVentaCabeceras.AsNoTracking() on d.IdComprobante equals c.IdComprobante
                    join a in _context.Articulos.AsNoTracking() on d.IdArticulo equals a.IdArticulo
                    where c.Fecha >= start && c.Fecha < end && c.Estado == "E" && d.Precio > 15m
                          && almacenesActivos.Contains(c.IdAlmacen)
                    select new { d, c, a };

            if (idAlmacenForzado.HasValue)
                q = q.Where(x => x.c.IdAlmacen == idAlmacenForzado.Value);
            else if (idAlmacen.HasValue && idAlmacen.Value > 0)
                q = q.Where(x => x.c.IdAlmacen == idAlmacen.Value);

            var lineasFiltradas = lineas?
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Select(l => l.Trim())
                .ToList();

            if (lineasFiltradas is { Count: > 0 })
            {
                q = q.Where(x => x.a.Linea != null && lineasFiltradas.Contains(x.a.Linea));
            }

            var familiasFiltradas = familias?
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(f => f.Trim())
                .ToList();

            if (familiasFiltradas is { Count: > 0 })
            {
                q = q.Where(x => x.a.Familia != null && familiasFiltradas.Contains(x.a.Familia));
            }

            var resultado = await q
                .GroupBy(x => new { x.d.IdArticulo, x.d.Descripcion, x.a.Linea, x.a.Familia, x.a.Talla })
                .Select(g => new
                {
                    Codigo = g.Key.IdArticulo,
                    Descripcion = g.Key.Descripcion,
                    Linea = g.Key.Linea,
                    Familia = g.Key.Familia ?? string.Empty,
                    Talla = g.Key.Talla,
                    TotalUnidadesVendidas = g.Sum(x => x.d.Cantidad),
                    TotalImporte = g.Sum(x => x.d.Total)
                })
                .OrderBy(x => x.TotalUnidadesVendidas)
                .ThenBy(x => x.TotalImporte)
                .Take(top)
                .ToListAsync();

            var resultadoFinal = resultado
                .Select(item =>
                {
                    var desc = item.Descripcion ?? item.Codigo;
                    if (!string.IsNullOrWhiteSpace(item.Talla) &&
                        !item.Talla.Equals("No Aplica", StringComparison.OrdinalIgnoreCase) &&
                        !desc.Contains(item.Talla, StringComparison.OrdinalIgnoreCase))
                    {
                        desc = $"{desc} {item.Talla}".Trim();
                    }
                    return new TopArticuloDTO
                    {
                        Codigo = item.Codigo,
                        Descripcion = desc,
                        Linea = item.Linea,
                        Familia = item.Familia,
                        TotalUnidadesVendidas = item.TotalUnidadesVendidas,
                        TotalImporte = item.TotalImporte
                    };
                })
                .ToList();

            return Ok(resultadoFinal);
        }

        [Authorize]
        [HttpGet("reporte-top20-articulos")]
        public async Task<IActionResult> ReporteTop20Articulos(
            [FromQuery] DateTime? desde,
            [FromQuery] DateTime? hasta,
            [FromQuery] int? idAlmacen,
            [FromQuery] List<string>? lineas,
            [FromQuery] List<string>? familias,
            [FromQuery] int top = 20)
        {
            var start = (desde ?? DateTime.Today).Date;
            var end = (hasta ?? DateTime.Today).Date.AddDays(1);
            top = top <= 0 ? 20 : top;

            var cargo = User.FindFirst("Cargo")?.Value;
            var idAlmClaim = User.FindFirst("IdAlmacen")?.Value;

            // Si es CAJERO, se fuerza su almacén del token.
            int? idAlmacenForzado = null;
            if (string.Equals(cargo, "CAJERO", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(idAlmClaim, out var alm))
            {
                idAlmacenForzado = alm;
            }

            var almacenesActivos = await ObtenerIdsAlmacenesActivosAsync();

            var q = from d in _context.ComprobanteDeVentaDetalles.AsNoTracking()
                    join c in _context.ComprobanteDeVentaCabeceras.AsNoTracking() on d.IdComprobante equals c.IdComprobante
                    join a in _context.Articulos.AsNoTracking() on d.IdArticulo equals a.IdArticulo
                    where c.Fecha >= start && c.Fecha < end && c.Estado == "E"
                          && almacenesActivos.Contains(c.IdAlmacen)
                    select new { d, c, a };

            if (idAlmacenForzado.HasValue)
                q = q.Where(x => x.c.IdAlmacen == idAlmacenForzado.Value);
            else if (idAlmacen.HasValue && idAlmacen.Value > 0)
                q = q.Where(x => x.c.IdAlmacen == idAlmacen.Value);

            var lineasFiltradas = lineas?
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Select(l => l.Trim())
                .ToList();

            if (lineasFiltradas is { Count: > 0 })
            {
                q = q.Where(x => x.a.Linea != null && lineasFiltradas.Contains(x.a.Linea));
            }

            var familiasFiltradas = familias?
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(f => f.Trim())
                .ToList();

            if (familiasFiltradas is { Count: > 0 })
            {
                q = q.Where(x => x.a.Familia != null && familiasFiltradas.Contains(x.a.Familia));
            }

            var articulosAgrupados = await q
                .GroupBy(x => x.d.IdArticulo)
                .Select(g => new
                {
                    Codigo = g.Key,
                    Descripcion = g.Select(x => x.d.Descripcion).FirstOrDefault(),
                    Linea = g.Select(x => x.a.Linea).FirstOrDefault(),
                    Familia = g.Select(x => x.a.Familia).FirstOrDefault(),
                    Talla = g.Select(x => x.a.Talla).FirstOrDefault(),
                    TotalUnidadesVendidas = g.Sum(x => x.d.Cantidad),
                    TotalImporte = g.Sum(x => x.d.Total)
                })
                .OrderByDescending(x => x.TotalImporte)
                .Take(top)
                .ToListAsync();

            static string LimpiarDescripcion(string? descripcion, string codigo)
            {
                var texto = (descripcion ?? string.Empty)
                    .Replace("No Aplica", string.Empty, StringComparison.OrdinalIgnoreCase);

                var normalizado = string.Join(" ", texto
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

                normalizado = normalizado.Trim();

                return string.IsNullOrWhiteSpace(normalizado) ? codigo : normalizado;
            }

            var resultado = articulosAgrupados
                .Select(item =>
                {
                    var desc = LimpiarDescripcion(item.Descripcion, item.Codigo);
                    // Si el artículo tiene talla directa (pre-variantes) y no está ya en la descripción, agregarla
                    if (!string.IsNullOrWhiteSpace(item.Talla) &&
                        !item.Talla.Equals("No Aplica", StringComparison.OrdinalIgnoreCase) &&
                        !desc.Contains(item.Talla, StringComparison.OrdinalIgnoreCase))
                    {
                        desc = $"{desc} {item.Talla}".Trim();
                    }
                    return new TopArticuloDTO
                    {
                        Codigo = item.Codigo,
                        Descripcion = desc,
                        Linea = item.Linea ?? string.Empty,
                        Familia = item.Familia ?? string.Empty,
                        TotalUnidadesVendidas = item.TotalUnidadesVendidas,
                        TotalImporte = item.TotalImporte
                    };
                })
                .ToList();

            return Ok(resultado);
        }

        [Authorize]
        [HttpGet("catalogo-marcas-articulos")]
        public async Task<ActionResult<List<MarcaCatalogoDTO>>> GetCatalogoMarcasArticulos([FromQuery] string? q)
        {
            var raw = await _context.Articulos.AsNoTracking()
                .Where(a => a.Estado && a.Marca != null && a.Marca != "")
                .Select(a => a.Marca!)
                .ToListAsync();

            var grupos = raw
                .Where(ReporteSeparacionTexto.EsDimensionConValor)
                .GroupBy(ReporteSeparacionTexto.NormalizarClave)
                .Where(g => !string.IsNullOrEmpty(g.Key))
                .Select(g => new MarcaCatalogoDTO
                {
                    Clave = g.Key,
                    Etiqueta = ReporteSeparacionTexto.EtiquetaCanonica(g)
                })
                .OrderBy(x => x.Etiqueta, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (!string.IsNullOrWhiteSpace(q))
            {
                var t = q.Trim();
                grupos = grupos
                    .Where(x => x.Etiqueta.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                                x.Clave.Contains(t, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            return Ok(grupos);
        }

        [Authorize]
        [HttpPost("reporte-separacion-por-marcas")]
        public async Task<ActionResult<ReporteSeparacionDTO>> PostReporteSeparacionPorMarcas(
            [FromBody] ReporteSeparacionPorMarcasRequest? body)
        {
            if (body?.MarcasClave == null || body.MarcasClave.Count == 0)
            {
                return BadRequest("Seleccione al menos una marca.");
            }

            var marcasSet = new HashSet<string>(
                body.MarcasClave
                    .Select(ReporteSeparacionTexto.NormalizarClave)
                    .Where(k => k.Length > 0),
                StringComparer.Ordinal);

            if (marcasSet.Count == 0)
            {
                return BadRequest("Seleccione al menos una marca válida.");
            }

            var start = body.Desde.Date;
            var end = body.Hasta.Date.AddDays(1);
            var top = body.Top <= 0 ? 50 : body.Top;

            var cargo = User.FindFirst("Cargo")?.Value;
            var idAlmClaim = User.FindFirst("IdAlmacen")?.Value;
            int? idAlmacenForzado = null;
            if (string.Equals(cargo, "CAJERO", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(idAlmClaim, out var almCajero))
            {
                idAlmacenForzado = almCajero;
            }

            var almacenesActivos = await ObtenerIdsAlmacenesActivosAsync();

            var baseQuery = from d in _context.ComprobanteDeVentaDetalles.AsNoTracking()
                            join c in _context.ComprobanteDeVentaCabeceras.AsNoTracking() on d.IdComprobante equals c.IdComprobante
                            join a in _context.Articulos.AsNoTracking() on d.IdArticulo equals a.IdArticulo
                            where c.Fecha >= start && c.Fecha < end && c.Estado == "E"
                                  && almacenesActivos.Contains(c.IdAlmacen)
                            select new { d, c, a };

            if (idAlmacenForzado.HasValue)
            {
                baseQuery = baseQuery.Where(x => x.c.IdAlmacen == idAlmacenForzado.Value);
            }
            else if (body.IdAlmacen.HasValue && body.IdAlmacen.Value > 0)
            {
                baseQuery = baseQuery.Where(x => x.c.IdAlmacen == body.IdAlmacen.Value);
            }

            var familiasFiltro = (body.Familias ?? Enumerable.Empty<string>())
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(f => f.Trim())
                .Distinct()
                .ToList();
            if (familiasFiltro.Count > 0)
            {
                baseQuery = baseQuery.Where(x => familiasFiltro.Contains(x.a.Familia));
            }

            var modelosFiltro = (body.Modelos ?? Enumerable.Empty<string>())
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Select(m => m.Trim())
                .Distinct()
                .ToList();
            if (modelosFiltro.Count > 0)
            {
                baseQuery = baseQuery.Where(x => modelosFiltro.Contains(x.a.Modelo));
            }

            var rows = await baseQuery
                .Select(x => new
                {
                    x.d.Cantidad,
                    x.d.Total,
                    x.d.IdVariante,
                    x.d.IdArticulo,
                    Marca = x.a.Marca,
                    TallaArt = x.a.Talla,
                    ColorArt = x.a.Color
                })
                .ToListAsync();

            var variantIds = rows.Where(r => r.IdVariante != null).Select(r => r.IdVariante!.Value).Distinct().ToList();
            var variantDict = await _context.ArticuloVariantes.AsNoTracking()
                .Where(v => variantIds.Contains(v.IdVariante))
                .ToDictionaryAsync(v => v.IdVariante);

            var tallaPuntos = new List<(string Raw, int Qty, decimal Total)>();
            var colorPuntos = new List<(string Raw, int Qty, decimal Total)>();
            var comboPuntos = new List<(string TallaRaw, string ColorRaw, int Qty, decimal Total)>();

            foreach (var r in rows)
            {
                if (!ReporteSeparacionTexto.EsDimensionConValor(r.Marca))
                {
                    continue;
                }

                var claveMarca = ReporteSeparacionTexto.NormalizarClave(r.Marca);
                if (string.IsNullOrEmpty(claveMarca) || !marcasSet.Contains(claveMarca))
                {
                    continue;
                }

                string talla;
                string color;
                if (r.IdVariante.HasValue &&
                    variantDict.TryGetValue(r.IdVariante.Value, out var v) &&
                    string.Equals(v.IdArticulo.Trim(), r.IdArticulo.Trim(), StringComparison.Ordinal))
                {
                    talla = v.Talla;
                    color = v.Color;
                }
                else
                {
                    talla = r.TallaArt;
                    color = r.ColorArt;
                }

                if (ReporteSeparacionTexto.EsDimensionConValor(talla))
                {
                    tallaPuntos.Add((talla.Trim(), r.Cantidad, r.Total));
                }

                if (ReporteSeparacionTexto.EsDimensionConValor(color))
                {
                    colorPuntos.Add((color.Trim(), r.Cantidad, r.Total));
                }

                if (body.IncluirCombinacionTallaColor &&
                    ReporteSeparacionTexto.EsDimensionConValor(talla) &&
                    ReporteSeparacionTexto.EsDimensionConValor(color))
                {
                    comboPuntos.Add((talla.Trim(), color.Trim(), r.Cantidad, r.Total));
                }
            }

            static List<MetricaSeparacionDTO> BuildMetricasNormalizadas(
                List<(string Raw, int Qty, decimal Total)> puntos,
                int takeTop)
            {
                var agregados = puntos
                    .Select(p => (Key: ReporteSeparacionTexto.NormalizarClave(p.Raw), p.Raw, p.Qty, p.Total))
                    .Where(x => !string.IsNullOrEmpty(x.Key))
                    .GroupBy(x => x.Key, StringComparer.Ordinal)
                    .Select(g => (
                        Nombre: ReporteSeparacionTexto.EtiquetaCanonica(g.Select(x => x.Raw)),
                        Cantidad: g.Sum(x => x.Qty),
                        TotalIngresos: g.Sum(x => x.Total)))
                    .ToList();

                var totalCantidad = agregados.Sum(x => x.Cantidad);
                if (totalCantidad == 0)
                {
                    return new List<MetricaSeparacionDTO>();
                }

                return agregados
                    .OrderByDescending(x => x.Cantidad)
                    .Take(takeTop)
                    .Select(x => new MetricaSeparacionDTO
                    {
                        Nombre = x.Nombre,
                        CantidadVendida = x.Cantidad,
                        TotalIngresos = x.TotalIngresos,
                        Porcentaje = Math.Round(100m * x.Cantidad / totalCantidad, 2, MidpointRounding.AwayFromZero)
                    })
                    .ToList();
            }

            static List<MetricaSeparacionDTO> BuildMetricasCombinacionTallaColor(
                List<(string TallaRaw, string ColorRaw, int Qty, decimal Total)> puntos,
                int takeTop)
            {
                var agregados = puntos
                    .Select(p => (
                        Tk: ReporteSeparacionTexto.NormalizarClave(p.TallaRaw),
                        Ck: ReporteSeparacionTexto.NormalizarClave(p.ColorRaw),
                        p.TallaRaw,
                        p.ColorRaw,
                        p.Qty,
                        p.Total))
                    .Where(x => !string.IsNullOrEmpty(x.Tk) && !string.IsNullOrEmpty(x.Ck))
                    .GroupBy(x => x.Tk + "\u001f" + x.Ck, StringComparer.Ordinal)
                    .Select(g =>
                    {
                        var nombreTalla = ReporteSeparacionTexto.EtiquetaCanonica(g.Select(x => x.TallaRaw));
                        var nombreColor = ReporteSeparacionTexto.EtiquetaCanonica(g.Select(x => x.ColorRaw));
                        return (
                            Nombre: $"{nombreTalla} — {nombreColor}",
                            Cantidad: g.Sum(x => x.Qty),
                            TotalIngresos: g.Sum(x => x.Total));
                    })
                    .ToList();

                var totalCantidad = agregados.Sum(x => x.Cantidad);
                if (totalCantidad == 0)
                {
                    return new List<MetricaSeparacionDTO>();
                }

                return agregados
                    .OrderByDescending(x => x.Cantidad)
                    .Take(takeTop)
                    .Select(x => new MetricaSeparacionDTO
                    {
                        Nombre = x.Nombre,
                        CantidadVendida = x.Cantidad,
                        TotalIngresos = x.TotalIngresos,
                        Porcentaje = Math.Round(100m * x.Cantidad / totalCantidad, 2, MidpointRounding.AwayFromZero)
                    })
                    .ToList();
            }

            var dto = new ReporteSeparacionDTO
            {
                VentasPorTalla = BuildMetricasNormalizadas(tallaPuntos, top),
                VentasPorColor = BuildMetricasNormalizadas(colorPuntos, top),
                VentasPorCombinacionTallaColor = body.IncluirCombinacionTallaColor
                    ? BuildMetricasCombinacionTallaColor(comboPuntos, top)
                    : new List<MetricaSeparacionDTO>()
            };

            return Ok(dto);
        }

        [Authorize(Roles = "ADMINISTRADOR,ALMACEN")]
        [HttpPost("calculo-distribucion")]
        public async Task<IActionResult> CalcularDistribucion([FromBody] CalculoDistribucionRequest request)
        {
            if (request?.Familias == null || request.Familias.Count == 0)
            {
                return BadRequest("Debes enviar al menos una familia con su cantidad.");
            }

            var almacenOrigen = await ObtenerAlmacenUsuarioAsync();
            if (!almacenOrigen.HasValue)
            {
                return BadRequest("No se encontró el almacén asociado al usuario.");
            }
            if (almacenOrigen.Value != IdAlmacenDistribucion)
            {
                return StatusCode(StatusCodes.Status403Forbidden, "No puede ingresar al Cálculo de Distribución");
            }

            var (resultados, errores) = await CalcularDistribucionInterno(almacenOrigen.Value, request);
            if (errores.Any())
            {
                return BadRequest(string.Join(" ", errores));
            }

            return Ok(resultados);
        }

        [Authorize(Roles = "ADMINISTRADOR,ALMACEN")]
        [HttpPost("calculo-distribucion/export")]
        public async Task<IActionResult> ExportarCalculoDistribucion([FromBody] CalculoDistribucionRequest request)
        {
            if (request?.Familias == null || request.Familias.Count == 0)
            {
                return BadRequest("Debes enviar al menos una familia con su cantidad.");
            }

            var almacenOrigen = await ObtenerAlmacenUsuarioAsync();
            if (!almacenOrigen.HasValue)
            {
                return BadRequest("No se encontró el almacén asociado al usuario.");
            }
            if (almacenOrigen.Value != IdAlmacenDistribucion)
            {
                return StatusCode(StatusCodes.Status403Forbidden, "No puede ingresar al Cálculo de Distribución");
            }

            var (resultados, errores) = await CalcularDistribucionInterno(almacenOrigen.Value, request);
            if (errores.Any())
            {
                return BadRequest(string.Join(" ", errores));
            }

            if (!resultados.Any())
            {
                return BadRequest("No se encontraron datos para exportar.");
            }

            using var workbook = CrearLibroCalculoDistribucion(resultados);
            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            stream.Position = 0;

            var fileName = $"CalculoDistribucion_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
            var contentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
            return File(stream.ToArray(), contentType, fileName);
        }

        [Authorize]
        [HttpGet("emisor")]
        public async Task<IActionResult> ObtenerDatosEmisor()
        {
            // Obtener el ID de usuario desde el token (si estás usando Claims), o ajusta como necesites
            var userIdClaim = User.FindFirst("userId")?.Value;

            if (string.IsNullOrEmpty(userIdClaim))
                return Unauthorized("El token no contiene el ID de usuario.");

            if (!int.TryParse(userIdClaim, out var userId))
                return BadRequest("ID de usuario inválido.");

            var usuario = await _context.Usuarios
                .Include(u => u.IdPersonalNavigation)
                .ThenInclude(p => p.IdAlmacenNavigation)
                .FirstOrDefaultAsync(u => u.IdUsuario == userId);

            if (usuario == null || usuario.IdPersonalNavigation?.IdAlmacenNavigation == null)
                return NotFound("No se encontró el almacén asociado al usuario.");

            var almacen = usuario.IdPersonalNavigation.IdAlmacenNavigation;

            var emisor = new
            {
                Ruc = almacen.Ruc,
                RazonSocial = almacen.RazonSocial,
                Direccion = almacen.Direccion,
                Ubigeo = almacen.Ubigeo
            };

            return Ok(emisor);
        }

        [HttpGet("pendientes-sunat")]
        [Authorize]
        public async Task<IActionResult> ObtenerPendientesSunat([FromQuery] DateTime? fecha, [FromQuery] int? idAlmacen)
        {
            var day = (fecha ?? DateTime.Today).Date;
            var start = day;
            var end = day.AddDays(1);

            var q = from c in _context.ComprobanteDeVentaCabeceras.AsNoTracking()
                    join f in _context.Comprobantes.AsNoTracking().Where(x => !x.EsNota)
                        on c.IdComprobante equals f.IdComprobante into cf
                    from f in cf.DefaultIfEmpty()
                    join a in _context.Almacens.AsNoTracking() on c.IdAlmacen equals a.IdAlmacen
                    join t in _context.TipoDocumentoVenta.AsNoTracking() on c.IdTipoDocumento equals t.IdTipoDocumentoVenta
                    where c.Fecha >= start && c.Fecha < end
                          && c.IdTipoDocumento != 4 // excluir TICKET
                          && (f == null || f.EnviadoSunat == false || f.EnviadoSunat == null)
                    select new
                    {
                        c.IdComprobante,
                        c.IdAlmacen,
                        Tienda = a.Nombre,
                        TipoDoc = t.Descripcion,
                        c.Serie,
                        c.Numero,
                        c.Apagar,
                        c.Fecha,
                        IdFe = (int?)(f != null ? f.IdFe : 0),
                        Hash = f != null ? f.Hash : null,
                        EnviadoSunat = f != null && f.EnviadoSunat == true,
                        FechaEnvio = f != null ? f.FechaEnvio : null,
                        FechaRespuestaSunat = f != null ? f.FechaRespuestaSunat : null,
                        RespuestaSunat = f != null ? f.RespuestaSunat : null,
                        TicketSunat = f != null ? f.TicketSunat : null,
                        Xml = f != null ? f.Xml : null
                    };

            if (idAlmacen.HasValue && idAlmacen.Value > 0)
                q = q.Where(x => x.IdAlmacen == idAlmacen.Value);

            var rows = await q
                .OrderBy(x => x.Tienda).ThenBy(x => x.Serie).ThenBy(x => x.Numero)
                .ToListAsync();

            //Nada de ToString("...")/PadLeft en LINQ-to-Entities; aquí ya es LINQ-to-Objects
            var pendientes = rows.Select(x => new PendienteSunatDTO
            {
                IdFe = x.IdFe ?? 0,
                IdAlmacen = x.IdAlmacen,
                Tienda = x.Tienda,
                TipoDoc = x.TipoDoc,
                Numero = $"{x.Serie}-{x.Numero:D8}",
                Fecha = x.Fecha.ToString("dd/MM/yyyy"),
                Apagar = x.Apagar,
                Hash = x.Hash ?? string.Empty,
                EnviadoSunat = x.EnviadoSunat,
                FechaEnvio = x.FechaEnvio,
                FechaRespuestaSunat = x.FechaRespuestaSunat,
                RespuestaSunat = x.RespuestaSunat,
                TicketSunat = x.TicketSunat,
                Xml = x.Xml,
                IdComprobante = x.IdComprobante,
                EstadoSunat = "Pendiente"
            }).ToList();

            return Ok(pendientes);
        }

        // GET: api/ventas/xml/123
        [HttpGet("xml/{idComprobante:int}")]
        [Authorize]
        public async Task<IActionResult> ObtenerXml(int idComprobante)
        {
            var xml = await _context.Comprobantes
                .Where(c => c.IdComprobante == idComprobante && !c.EsNota)
                .Select(c => c.Xml)
                .FirstOrDefaultAsync();

            if (string.IsNullOrWhiteSpace(xml))
                return NotFound("No hay XML almacenado para este comprobante.");

            return Content(xml, "application/xml");
        }

        // PUT: api/ventas/xml/123  (body: { "xml": "<Invoice .../>" })
        public class XmlUpdateDTO { public string Xml { get; set; } = string.Empty; }

        [HttpPut("xml/{idComprobante:int}")]
        [Authorize(Roles = "ADMINISTRADOR")] // si quieres restringir edición
        public async Task<IActionResult> ActualizarXml(int idComprobante, [FromBody] XmlUpdateDTO body)
        {
            if (body is null || string.IsNullOrWhiteSpace(body.Xml))
                return BadRequest("XML vacío.");

            var comp = await _context.Comprobantes
                .FirstOrDefaultAsync(c => c.IdComprobante == idComprobante && !c.EsNota);
            if (comp == null) return NotFound("Comprobante no existe.");

            // Guardamos el XML editado y lo dejamos como pendiente
            comp.Xml = body.Xml;
            comp.EnviadoSunat = false;
            comp.Estado = true;                  // NO borrar
            comp.RespuestaSunat = null;
            comp.TicketSunat = null;
            comp.FechaEnvio = null;
            comp.FechaRespuestaSunat = null;
            await _context.SaveChangesAsync();

            return Ok("XML actualizado. (Asegúrate que esté firmado para re-enviar)");
        }

        [HttpPost("reintentar/{idComprobante:int}")]
        [Authorize]
        public async Task<IActionResult> ReintentarDesdeXml(int idComprobante, [FromQuery] string modo = "bill")
        {
            // 1) Comprobante (XML) — solo filas de venta (no NC)
            var comp = await _context.Comprobantes
                .FirstOrDefaultAsync(c => c.IdComprobante == idComprobante && !c.EsNota);
            if (comp == null) return NotFound("Comprobante no existe.");
            if (string.IsNullOrWhiteSpace(comp.Xml)) return BadRequest("No hay XML para enviar.");

            // 2) Cabecera (serie, número, tipo, almacén)
            var cab = await _context.ComprobanteDeVentaCabeceras
                .Include(c => c.IdTipoDocumentoNavigation)
                .FirstOrDefaultAsync(c => c.IdComprobante == idComprobante);
            if (cab == null) return NotFound("Cabecera no encontrada.");

            // 3) Almacén (RUC, SOL)
            var alm = await _context.Almacens
                .Where(a => a.IdAlmacen == cab.IdAlmacen)
                .Select(a => new { a.Ruc, a.UsuarioSol, a.ClaveSol })
                .FirstOrDefaultAsync();
            if (alm == null || string.IsNullOrWhiteSpace(alm.Ruc) ||
                string.IsNullOrWhiteSpace(alm.UsuarioSol) || string.IsNullOrWhiteSpace(alm.ClaveSol))
                return BadRequest("Credenciales SUNAT incompletas para el almacén.");

            // 4) Nombre SUNAT
            string tipo = MapTipoSunat(cab.IdTipoDocumento); // "01","03","07","08"
            string serie = cab.Serie ?? "";
            string numero = cab.Numero.ToString("D8");
            string baseName = $"{alm.Ruc}-{tipo}-{serie}-{numero}";

            // 5) Guardar XML (debe estar FIRMAdo; si no, SUNAT fallará 1032/1033)
            var tmpDir = Path.Combine(Path.GetTempPath(), "sunat-retry");
            Directory.CreateDirectory(tmpDir);
            var xmlPath = Path.Combine(tmpDir, baseName + ".xml");
            await System.IO.File.WriteAllTextAsync(xmlPath, comp.Xml);

            // 6) Comprimir y enviar (tu servicio)
            var zipPath = _facturacionService.ComprimirArchivo(xmlPath);
            if (!System.IO.File.Exists(zipPath))
                return StatusCode(500, "No se pudo comprimir el XML.");

            if (modo.Equals("bill", StringComparison.OrdinalIgnoreCase))
            {
                var resp = await _facturacionService.EnviarFacturaAsync(zipPath, alm.UsuarioSol!, alm.ClaveSol!);

                comp.EnviadoSunat = resp.exito;
                comp.RespuestaSunat = resp.mensaje;
                comp.TicketSunat = string.IsNullOrWhiteSpace(resp.ticket) ? null : resp.ticket;
                comp.FechaEnvio = DateTime.Now;
                comp.FechaRespuestaSunat = DateTime.Now;

                await _context.SaveChangesAsync();

                return resp.exito
                    ? Ok($"Aceptado: {resp.mensaje}")
                    : BadRequest($"Rechazado: {resp.mensaje}");
            }
            else if (modo.Equals("resumen", StringComparison.OrdinalIgnoreCase))
            {
                comp.EnviadoSunat = false; // queda pendiente para RC
                await _context.SaveChangesAsync();
                return Ok("Marcado como pendiente para incluir en el Resumen Diario.");
            }

            return BadRequest("Modo inválido. Usa 'bill' o 'resumen'.");
        }

        private static string MapTipoSunat(int idTipoDocumento) => idTipoDocumento switch
        {
            1 or 5 => "03", // Boleta / Boleta M
            2 or 6 => "01", // Factura / Factura M
            7 => "07",  // Nota de Crédito
            8 => "08",  // Nota de Débito
            _ => "00"
        };

        [HttpPost("regenerar-y-enviar/{idComprobante:int}")]
        [Authorize(Roles = "ADMINISTRADOR")]
        public async Task<IActionResult> RegenerarYEnviar(int idComprobante)
        {
            // 1) Cabecera y detalles
            var cab = await _context.ComprobanteDeVentaCabeceras
                .Include(c => c.ComprobanteDeVentaDetalles)
                .Include(c => c.IdTipoDocumentoNavigation)
                .FirstOrDefaultAsync(c => c.IdComprobante == idComprobante);
            if (cab == null) return NotFound("Cabecera no encontrada.");

            // 2) Almacén (RUC, SOL)
            var alm = await _context.Almacens
                .Where(a => a.IdAlmacen == cab.IdAlmacen)
                .Select(a => new { a.Ruc, a.RazonSocial, a.Direccion, a.Ubigeo, a.Dpd, a.UsuarioSol, a.ClaveSol })
                .FirstOrDefaultAsync();
            if (alm == null || string.IsNullOrWhiteSpace(alm.Ruc) ||
                string.IsNullOrWhiteSpace(alm.UsuarioSol) || string.IsNullOrWhiteSpace(alm.ClaveSol))
                return BadRequest("Configuración SUNAT incompleta para el almacén.");

            // 3) Mapear a tu DTO (como en tu GenerarResumenDiario)
            var dpd = (alm.Dpd ?? "").Split(new[] { '-', ',' }, StringSplitOptions.RemoveEmptyEntries);
            string distrito = dpd.Length > 0 ? dpd[0].Trim() : "";
            string provincia = dpd.Length > 1 ? dpd[1].Trim() : "";
            string departamento = dpd.Length > 2 ? dpd[2].Trim() : "";

            var dto = new Models.SUNAT.DTOs.ComprobanteCabeceraDTO
            {
                IdComprobante = cab.IdComprobante,
                TipoDocumento = cab.IdTipoDocumentoNavigation.Abreviatura, // si tu generador espera "01/03", cámbialo aquí
                Serie = cab.Serie,
                Numero = cab.Numero,
                FechaEmision = cab.Fecha,
                HoraEmision = cab.Fecha.TimeOfDay,
                RucEmisor = alm.Ruc ?? "",
                RazonSocialEmisor = alm.RazonSocial ?? "",
                DireccionEmisor = alm.Direccion ?? "",
                UbigeoEmisor = alm.Ubigeo ?? "",
                DepartamentoEmisor = departamento,
                ProvinciaEmisor = provincia,
                DistritoEmisor = distrito,
                DocumentoCliente = cab.Dniruc ?? "",
                TipoDocumentoCliente = (cab.Dniruc != null && cab.Dniruc.Length == 11) ? "6" : "1",
                NombreCliente = cab.Nombre,
                DireccionCliente = cab.Direccion ?? "",
                SubTotal = cab.SubTotal,
                Igv = cab.Igv,
                Total = cab.Total,
                Detalles = cab.ComprobanteDeVentaDetalles.Select(d => new Models.SUNAT.DTOs.ComprobanteDetalleDTO
                {
                    Item = d.Item,
                    CodigoItem = d.IdArticulo,
                    DescripcionItem = d.Descripcion,
                    UnidadMedida = d.UnidadMedida,
                    Cantidad = d.Cantidad,
                    PrecioUnitarioConIGV = d.Precio,
                    PrecioUnitarioSinIGV = cab.IdAlmacen == 1024 ? d.Precio : Math.Round(d.Precio / 1.18m, 2),
                    IGV = cab.IdAlmacen == 1024 ? 0m : Math.Round((d.Precio * d.Cantidad) - (d.Precio * d.Cantidad / 1.18m), 2)
                }).ToList()
            };

            if (cab.IdAlmacen == 1024)
            {
                dto.Igv = 0m;
                dto.SubTotal = Math.Round(dto.Detalles.Sum(d => d.TotalSinIGV), 2);
                dto.Total = dto.SubTotal;
            }
            // 4) Rutas y nombre SUNAT
            var tipo = MapTipoSunat(cab.IdTipoDocumento);
            var baseName = $"{alm.Ruc}-{tipo}-{cab.Serie}-{cab.Numero:D8}";
            var tmpDir = Path.Combine(Path.GetTempPath(), "sunat-retry");
            Directory.CreateDirectory(tmpDir);
            var xmlPath = Path.Combine(tmpDir, baseName + ".xml");

            // 5) Generar y firmar con TU servicio
            var gen = await _facturacionService.GenerarYFirmarFacturaAsync(dto, xmlPath);
            if (!gen.exito) return BadRequest($"Error al firmar: {gen.mensaje}");

            // 6) Guardar/actualizar en tabla Comprobantes (solo filas de venta, no NC)
            var comp = await _context.Comprobantes
                .FirstOrDefaultAsync(c => c.IdComprobante == idComprobante && !c.EsNota);
            var xmlFirmado = await System.IO.File.ReadAllTextAsync(xmlPath);

            if (comp == null)
            {
                comp = new Comprobante
                {
                    IdComprobante = idComprobante,
                    Hash = gen.hash ?? string.Empty,
                    Xml = xmlFirmado,
                    EnviadoSunat = false,
                    Estado = true,
                    EsNota = false
                };
                _context.Comprobantes.Add(comp);
            }
            else
            {
                comp.Xml = xmlFirmado;
                comp.Hash = gen.hash ?? comp.Hash;
                comp.EnviadoSunat = false;
                comp.Estado = true;
                comp.RespuestaSunat = null;
                comp.TicketSunat = null;
                comp.FechaEnvio = null;
                comp.FechaRespuestaSunat = null;
            }
            await _context.SaveChangesAsync();

            // 7) Comprimir y enviar
            var zipPath = _facturacionService.ComprimirArchivo(xmlPath);
            var resp = await _facturacionService.EnviarFacturaAsync(zipPath, alm.UsuarioSol!, alm.ClaveSol!);

            comp.EnviadoSunat = resp.exito;
            comp.RespuestaSunat = resp.mensaje;
            comp.FechaEnvio = DateTime.Now;
            comp.FechaRespuestaSunat = DateTime.Now;
            comp.TicketSunat = string.IsNullOrWhiteSpace(resp.ticket) ? null : resp.ticket;
            await _context.SaveChangesAsync();

            return resp.exito ? Ok($"Aceptado: {resp.mensaje}") : BadRequest($"Rechazado: {resp.mensaje}");
        }

        [HttpPost("generar-resumen")]
        public async Task<IActionResult> GenerarResumenDiario([FromQuery] DateTime fecha, [FromQuery] int idAlmacen)
        {
            var datosAlmacen = await _context.Almacens
                .Where(a => a.IdAlmacen == idAlmacen)
                .Select(a => new { a.Nombre, a.Ruc, a.RazonSocial, a.Direccion, a.Ubigeo, a.Dpd, a.UsuarioSol, a.ClaveSol })
                .FirstOrDefaultAsync();

            if (datosAlmacen == null)
                return BadRequest("Almacén no encontrado");

            if (string.IsNullOrWhiteSpace(datosAlmacen.Ruc) ||
                string.IsNullOrWhiteSpace(datosAlmacen.UsuarioSol) ||
                string.IsNullOrWhiteSpace(datosAlmacen.ClaveSol))
                return BadRequest("Configuración SUNAT incompleta para el almacén");

            var pendientes = await (from c in _context.ComprobanteDeVentaCabeceras
                                    join f in _context.Comprobantes.Where(x => !x.EsNota)
                                        on c.IdComprobante equals f.IdComprobante into cf
                                    from f in cf.DefaultIfEmpty()
                                    where c.IdAlmacen == idAlmacen
                                          && c.Fecha.Date == fecha.Date
                                          && (c.IdTipoDocumento == 1 || c.IdTipoDocumento == 5)
                                          && (f == null || f.EnviadoSunat == false || f.EnviadoSunat == null || f.Estado == false)
                                    select c.IdComprobante)
                                   .ToListAsync();

            if (!pendientes.Any())
                return BadRequest("No hay comprobantes pendientes");

            var lista = new List<GSCommerceAPI.Models.SUNAT.DTOs.ComprobanteCabeceraDTO>();

            var dpdParts = (datosAlmacen.Dpd ?? "").Split(new[] { '-', ',' }, StringSplitOptions.RemoveEmptyEntries);
            string distrito = dpdParts.Length > 0 ? dpdParts[0].Trim() : string.Empty;
            string provincia = dpdParts.Length > 1 ? dpdParts[1].Trim() : string.Empty;
            string departamento = dpdParts.Length > 2 ? dpdParts[2].Trim() : string.Empty;

            foreach (var idComprobante in pendientes)
            {
                var cab = await _context.ComprobanteDeVentaCabeceras
                    .Include(c => c.ComprobanteDeVentaDetalles)
                    .Include(c => c.IdTipoDocumentoNavigation)
                    .FirstOrDefaultAsync(c => c.IdComprobante == idComprobante);

                if (cab == null) continue;

                var dto = new GSCommerceAPI.Models.SUNAT.DTOs.ComprobanteCabeceraDTO
                {
                    IdComprobante = cab.IdComprobante,
                    TipoDocumento = cab.IdTipoDocumentoNavigation.Abreviatura,
                    Serie = cab.Serie,
                    Numero = cab.Numero,
                    FechaEmision = cab.Fecha,
                    HoraEmision = cab.Fecha.TimeOfDay,
                    RucEmisor = datosAlmacen.Ruc ?? string.Empty,
                    RazonSocialEmisor = datosAlmacen.RazonSocial ?? string.Empty,
                    DireccionEmisor = datosAlmacen.Direccion ?? string.Empty,
                    UbigeoEmisor = datosAlmacen.Ubigeo ?? string.Empty,
                    DepartamentoEmisor = departamento,
                    ProvinciaEmisor = provincia,
                    DistritoEmisor = distrito,
                    DocumentoCliente = cab.Dniruc ?? string.Empty,
                    TipoDocumentoCliente = (cab.Dniruc != null && cab.Dniruc.Length == 11) ? "6" : "1",
                    NombreCliente = cab.Nombre,
                    DireccionCliente = cab.Direccion ?? string.Empty,
                    SubTotal = cab.SubTotal,
                    Igv = cab.Igv,
                    Total = cab.Total,
                    Detalles = cab.ComprobanteDeVentaDetalles.Select(d => new GSCommerceAPI.Models.SUNAT.DTOs.ComprobanteDetalleDTO
                    {
                        Item = d.Item,
                        CodigoItem = d.IdArticulo,
                        DescripcionItem = d.Descripcion,
                        UnidadMedida = d.UnidadMedida,
                        Cantidad = d.Cantidad,
                        PrecioUnitarioConIGV = d.Precio,
                        PrecioUnitarioSinIGV = cab.IdAlmacen == 1024 ? d.Precio : Math.Round(d.Precio / 1.18m, 2),
                        IGV = cab.IdAlmacen == 1024 ? 0m : Math.Round((d.Precio * d.Cantidad) - (d.Precio * d.Cantidad / 1.18m), 2)
                    }).ToList()
                };

                if (cab.IdAlmacen == 1024)
                {
                    dto.Igv = 0m;
                    dto.SubTotal = Math.Round(dto.Detalles.Sum(d => d.TotalSinIGV), 2);
                    dto.Total = dto.SubTotal;
                }

                lista.Add(dto);
            }

            var resultado = await _facturacionService.EnviarResumenDiario(lista);

            if (resultado.exito)
                return Ok(resultado.mensaje);

            return BadRequest(resultado.mensaje);
        }

        [HttpGet("libro-ventas-contable")]
        public async Task<IActionResult> DescargarLibroVentasContable([FromQuery] int anio, [FromQuery] int mes, [FromQuery] string? razonSocial)
        {
            var query = from c in _context.ComprobanteDeVentaCabeceras
                        join a in _context.Almacens on c.IdAlmacen equals a.IdAlmacen
                        where c.Fecha.Year == anio &&
                              c.Fecha.Month == mes &&
                              c.Estado == "E" &&
                              c.IdTipoDocumento != 4 &&
                              (string.IsNullOrEmpty(razonSocial) || a.RazonSocial == razonSocial)
                        select new
                        {
                            c.Fecha,
                            c.IdCliente,
                            c.Nombre,
                            c.Dniruc,
                            c.IdTipoDocumento,
                            c.Serie,
                            c.Numero,
                            c.SubTotal,
                            c.Igv,
                            c.Total,
                            c.TipoCambio
                        };

            var ventas = await query.OrderBy(v => v.Fecha).ToListAsync();

            using var wb = new XLWorkbook();
            var ws = wb.AddWorksheet("RegistroVentas");

            ws.Cell("A1").Value = "LIBRO DE VENTAS";
            ws.Cell("A2").Value = "Formato de Ingreso del Registro de Ventas";
            ws.Cell("A4").Value = "Año :";
            ws.Cell("B4").Value = anio;
            ws.Cell("A5").Value = "Mes :";
            ws.Cell("B5").Value = mes;
            ws.Cell("A7").Value = "TP =   01 Persona Natural,    02 Persona Jurídica,     03 No Domiciliado";
            ws.Cell("A8").Value = "TD =   1 DNI,   4 Carnet Extranjería,    6 RUC,    7 Pasaporte,    0 Otros";
            ws.Cell("K10").Value = "Nro.Registros (no Borrar)";
            ws.Cell("L10").Value = ventas.Count;

            string[] headers = new[]
            {
                "Fecha","Codigo","TP","Apellido Paterno","Apellido Materno","Primer Nombre","Segundo Nombre","Razon Social","TD","Nro.Doc.","Cod","Serie","Número","(N/E)","T.Cambio","Cuenta","Monto","Cuenta","Monto","Cuenta","Monto","F.Venc.","Glosa","C.Costo","Orden","Cod.Agen"
            };

            for (int i = 0; i < headers.Length; i++)
                ws.Cell(13, i + 1).Value = headers[i];

            int row = 14;
            foreach (var v in ventas)
            {
                string tp = (v.Dniruc != null && v.Dniruc.Length == 11) ? "02" : "01";
                string td = (v.Dniruc != null && v.Dniruc.Length == 11) ? "6" : (v.Dniruc != null && v.Dniruc.Length == 8 ? "1" : "0");

                ws.Cell(row, 1).Value = v.Fecha.ToString("yyyy/MM/dd");
                ws.Cell(row, 2).Value = v.IdCliente;
                ws.Cell(row, 3).Value = tp;

                if (tp == "02")
                {
                    ws.Cell(row, 8).Value = v.Nombre;
                }
                else
                {
                    var partes = (v.Nombre ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    string primerNombre = string.Empty, segundoNombre = string.Empty, apellidoPaterno = string.Empty, apellidoMaterno = string.Empty;

                    if (partes.Length >= 4)
                    {
                        primerNombre = partes[0];
                        segundoNombre = partes[1];
                        apellidoPaterno = partes[2];
                        apellidoMaterno = partes[3];
                    }
                    else if (partes.Length == 3)
                    {
                        primerNombre = partes[0];
                        apellidoPaterno = partes[1];
                        apellidoMaterno = partes[2];
                    }
                    else if (partes.Length == 2)
                    {
                        primerNombre = partes[0];
                        apellidoPaterno = partes[1];
                    }
                    else if (partes.Length == 1)
                    {
                        primerNombre = partes[0];
                    }

                    ws.Cell(row, 4).Value = apellidoPaterno;
                    ws.Cell(row, 5).Value = apellidoMaterno;
                    ws.Cell(row, 6).Value = primerNombre;
                    ws.Cell(row, 7).Value = segundoNombre;
                }
                ws.Cell(row, 9).Value = td;
                ws.Cell(row, 10).Value = v.Dniruc;
                ws.Cell(row, 11).Value = v.IdTipoDocumento;
                ws.Cell(row, 12).Value = v.Serie;
                ws.Cell(row, 13).Value = v.Numero;
                ws.Cell(row, 14).Value = v.Total;
                ws.Cell(row, 15).Value = v.TipoCambio;
                ws.Cell(row, 17).Value = v.SubTotal;
                ws.Cell(row, 19).Value = v.Igv;
                ws.Cell(row, 21).Value = v.Total;
                ws.Cell(row, 22).Value = v.Fecha.ToString("yyyy/MM/dd");
                row++;
            }

            using var stream = new MemoryStream();
            wb.SaveAs(stream);
            stream.Position = 0;
            var fileName = $"LibroVentas_{anio}_{mes:00}.xlsx";
            return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }

        [HttpGet("dias-pendientes-envio")]
        public async Task<IActionResult> ObtenerDiasPendientesEnvio([FromQuery] int anio, [FromQuery] int idAlmacen, [FromQuery] int tipoDoc)
        {
            var nombreAlmacen = await _context.Almacens
                .Where(a => a.IdAlmacen == idAlmacen)
                .Select(a => a.Nombre)
                .FirstOrDefaultAsync();

            var tiposBuscados = tipoDoc == 1
                ? new[] { "FACTURA", "FACTURA M" }
                : new[] { "BOLETA", "BOLETA M" };

            var dias = await _context.VComprobantes
                .Where(c => c.Tienda == nombreAlmacen &&
                            c.Fecha!.EndsWith($"/{anio}") &&
                            tiposBuscados.Any(t => c.TipoDoc.ToUpper().Contains(t)) &&
                            (c.EnviadoSunat == false || c.EnviadoSunat == null))
                .Select(c => c.Fecha)
                .Distinct()
                .ToListAsync();

            // Convertir a DateTime
            var fechas = dias
                .Select(d => DateTime.TryParse(d, out var f) ? f : (DateTime?)null)
                .Where(f => f != null)
                .Select(f => f!.Value)
                .ToList();

            return Ok(fechas);
        }

        /// <summary>
        /// Actualiza los detalles de una BOLETA M pendiente de envío a SUNAT
        /// Incluye ajuste de stock y registro en Kardex
        /// </summary>
        [HttpPut("{id}/detalles")]
        [Authorize]
        public async Task<IActionResult> ActualizarDetallesVenta(int id, [FromBody] List<GSCommerce.Client.Models.VentaDetalleDTO> detalles)
        {
            var cargo = User.FindFirst("Cargo")?.Value ?? string.Empty;
            if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
                return Forbid();

            // Obtener la cabecera de la venta
            var cab = await _context.ComprobanteDeVentaCabeceras
                .FirstOrDefaultAsync(c => c.IdComprobante == id);
            
            if (cab == null)
                return NotFound("Comprobante no encontrado.");

            // Solo permitir edición de BOLETA M (IdTipoDocumento = 5)
            if (cab.IdTipoDocumento != 5)
                return BadRequest("Solo se puede editar BOLETA M.");

            // Verificar que no esté ya enviada a SUNAT (solo fila de venta, no NC)
            var comp = await _context.Comprobantes
                .FirstOrDefaultAsync(c => c.IdComprobante == id && !c.EsNota);
            
            if (comp != null && comp.EnviadoSunat == true && !string.IsNullOrEmpty(comp.RespuestaSunat) && !comp.RespuestaSunat.Contains("Error"))
                return BadRequest("El comprobante ya fue enviado a SUNAT y no puede ser editado.");

            // Validar que haya al menos un detalle
            if (detalles == null || !detalles.Any())
                return BadRequest("Debe haber al menos un artículo.");

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                // Obtener detalles actuales para comparar y ajustar stock
                var detallesActuales = await _context.ComprobanteDeVentaDetalles
                    .Where(d => d.IdComprobante == id)
                    .ToListAsync();

                // Stock por artículo; las líneas de detalle pueden seguir llevando variante en comprobante.
                var cantidadesAnteriores = detallesActuales
                    .GroupBy(d => d.IdArticulo)
                    .ToDictionary(g => g.Key, g => g.Sum(d => d.Cantidad));

                var cantidadesNuevas = detalles
                    .GroupBy(d => d.CodigoItem)
                    .ToDictionary(g => g.Key, g => (int)g.Sum(d => d.Cantidad));

                var todosArticulos = cantidadesAnteriores.Keys
                    .Union(cantidadesNuevas.Keys)
                    .Distinct()
                    .ToList();

                var origenKardex = $"Edición BOLETA M: {cab.Serie}-{cab.Numero}";

                foreach (var idArt in todosArticulos)
                {
                    var cantidadAnterior = cantidadesAnteriores.GetValueOrDefault(idArt, 0);
                    var cantidadNueva = cantidadesNuevas.GetValueOrDefault(idArt, 0);
                    var diferencia = cantidadNueva - cantidadAnterior;

                    if (diferencia == 0) continue;

                    var stock = await IdVarianteUtil.BuscarStockAlmacenAsync(
                        _context.StockAlmacens, cab.IdAlmacen, idArt);

                    var saldoInicial = stock?.Stock ?? 0;

                    if (stock == null)
                    {
                        stock = new StockAlmacen
                        {
                            IdAlmacen = cab.IdAlmacen,
                            IdArticulo = idArt,
                            Stock = 0,
                            StockMinimo = 0
                        };
                        _context.StockAlmacens.Add(stock);
                    }

                    var precioArticulo = detalles.FirstOrDefault(d => d.CodigoItem == idArt)?.PrecioUnitario
                        ?? detallesActuales.FirstOrDefault(d => d.IdArticulo == idArt)?.Precio
                        ?? 0m;

                    if (diferencia > 0)
                    {
                        stock.Stock -= diferencia;
                        var saldoFinal = stock.Stock;

                        _context.Kardices.Add(new Kardex
                        {
                            IdAlmacen = cab.IdAlmacen,
                            IdArticulo = idArt,
                            IdVariante = null,
                            TipoMovimiento = "E",
                            Fecha = DateTime.Now,
                            SaldoInicial = saldoInicial,
                            Cantidad = diferencia,
                            SaldoFinal = saldoFinal,
                            Valor = precioArticulo,
                            Origen = origenKardex,
                            NoKardexGeneral = false
                        });
                    }
                    else
                    {
                        var cantidadDevolver = Math.Abs(diferencia);
                        stock.Stock += cantidadDevolver;
                        var saldoFinal = stock.Stock;

                        _context.Kardices.Add(new Kardex
                        {
                            IdAlmacen = cab.IdAlmacen,
                            IdArticulo = idArt,
                            IdVariante = null,
                            TipoMovimiento = "I",
                            Fecha = DateTime.Now,
                            SaldoInicial = saldoInicial,
                            Cantidad = cantidadDevolver,
                            SaldoFinal = saldoFinal,
                            Valor = precioArticulo,
                            Origen = origenKardex,
                            NoKardexGeneral = false
                        });
                    }
                }

                // Eliminar detalles actuales
                _context.ComprobanteDeVentaDetalles.RemoveRange(detallesActuales);

                // Insertar nuevos detalles
                int itemNum = 1;
                decimal totalVenta = 0m;
                
                foreach (var det in detalles)
                {
                    var nuevoDetalle = new ComprobanteDeVentaDetalle
                    {
                        IdComprobante = id,
                        Item = itemNum++,
                        IdArticulo = det.CodigoItem,
                        IdVariante = IdVarianteUtil.Normalizar(det.IdVariante),
                        Descripcion = det.DescripcionItem,
                        UnidadMedida = det.UnidadMedida ?? "NIU",
                        Cantidad = (int)det.Cantidad,
                        Precio = det.PrecioUnitario,
                        PorcentajeDescuento = det.PorcentajeDescuento,
                        Total = det.Total
                    };
                    
                    _context.ComprobanteDeVentaDetalles.Add(nuevoDetalle);
                    totalVenta += det.Total;
                }

                // Recalcular totales de la cabecera
                // IGV es 18% del total (precio ya incluye IGV)
                decimal igv = cab.IdAlmacen == 1024 ? 0m : Math.Round(totalVenta - (totalVenta / 1.18m), 2);
                decimal subTotal = totalVenta - igv;

                cab.SubTotal = subTotal;
                cab.Igv = igv;
                cab.Total = totalVenta;
                cab.Apagar = totalVenta;

                // --- ACTUALIZAR PAGO ORIGINAL (Para que cuadre en Arqueos de Caja) ---
                var pagosOriginales = await _context.DetallePagoVenta
                    .Where(p => p.IdComprobante == id)
                    .OrderBy(p => p.IdDetallePagoVenta)
                    .ToListAsync();

                if (pagosOriginales.Any())
                {
                    // Si existe al menos un pago, asignamos toda la diferencia al primer pago para cuadrar la caja
                    var primerPago = pagosOriginales.First();
                    decimal diferenciaTotal = totalVenta - pagosOriginales.Sum(p => p.Soles);
                    
                    if (diferenciaTotal != 0)
                    {
                        primerPago.Soles += diferenciaTotal;
                    }
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                // Retornar los datos actualizados
                var ventaActualizada = new GSCommerce.Client.Models.VentaDTO
                {
                    IdTipoDocumento = cab.IdTipoDocumento,
                    Serie = cab.Serie,
                    Numero = cab.Numero,
                    Fecha = cab.Fecha,
                    Dniruc = cab.Dniruc,
                    Nombre = cab.Nombre,
                    SubTotal = cab.SubTotal,
                    Igv = cab.Igv,
                    Total = cab.Total,
                    IdAlmacen = cab.IdAlmacen,
                    Detalles = detalles.Select((d, idx) => new GSCommerce.Client.Models.VentaDetalleDTO
                    {
                        Item = idx + 1,
                        CodigoItem = d.CodigoItem,
                        DescripcionItem = d.DescripcionItem,
                        UnidadMedida = d.UnidadMedida,
                        Cantidad = d.Cantidad,
                        PrecioUnitario = d.PrecioUnitario,
                        PorcentajeDescuento = d.PorcentajeDescuento,
                        Total = d.Total
                    }).ToList()
                };

                return Ok(ventaActualizada);
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return StatusCode(500, $"Error al actualizar detalles: {ex.Message}");
            }
        }

        [HttpPost("reenviar-sunat/{idComprobante:int}")]
        [Authorize]
        public async Task<IActionResult> ReenviarSunat(int idComprobante)
        {
            var cargo = User.FindFirst("Cargo")?.Value ?? string.Empty;
            if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
                return Forbid();

            var cab = await _context.ComprobanteDeVentaCabeceras
                .FirstOrDefaultAsync(c => c.IdComprobante == idComprobante);
            if (cab == null)
                return NotFound("Comprobante no encontrado.");

            if (cab.IdTipoDocumento == 4 || cab.IdTipoDocumento == 6)
                return BadRequest("El tipo de documento no permite reenvío a SUNAT.");

            var comp = await _context.Comprobantes
                .FirstOrDefaultAsync(c => c.IdComprobante == idComprobante && !c.EsNota);
            
            // Verificar si el comprobante realmente llegó a SUNAT
            // NO cambiar correlativo si:
            // - comp es NULL o RespuestaSUNAT es NULL/vacío (nunca se envió o falló antes de llegar)
            // - Contiene error [-2] (error al leer XML)
            // - Contiene errores de conexión
            // - EnviadoSunat es false y no hay fecha de envío (nunca se intentó enviar)
            bool nuncaLlegoASunat = false;
            
            if (comp == null)
            {
                nuncaLlegoASunat = true;
            }
            else if (string.IsNullOrWhiteSpace(comp.RespuestaSunat))
            {
                // RespuestaSunat es NULL o vacío = nunca llegó a SUNAT
                nuncaLlegoASunat = true;
            }
            else if (comp.RespuestaSunat.Contains("[-2]") ||
                     comp.RespuestaSunat.Contains("\"-2\"") ||
                     comp.RespuestaSunat.Contains("Error general al enviar a SUNAT") ||
                     comp.RespuestaSunat.Contains("Error de conexión"))
            {
                // Errores de conexión o lectura = nunca llegó a SUNAT
                nuncaLlegoASunat = true;
            }
            else if (comp.EnviadoSunat == false && comp.FechaEnvio == null)
            {
                // No se intentó enviar = nunca llegó a SUNAT
                nuncaLlegoASunat = true;
            }

            // Solo cambiar el correlativo si SÍ llegó a SUNAT pero fue rechazado
            if (!nuncaLlegoASunat)
            {
                // Obtener correlativo actual y asignar nuevo número
                var serieCorr = await _context.SerieCorrelativos
                .FirstOrDefaultAsync(s => s.IdAlmacen == cab.IdAlmacen &&
                                          s.IdTipoDocumentoVenta == cab.IdTipoDocumento &&
                                          s.Serie == cab.Serie);

                int nuevoNumero = serieCorr != null ? serieCorr.Correlativo + 1 : cab.Numero + 1;
                cab.Numero = nuevoNumero;
                if (serieCorr != null)
                    serieCorr.Correlativo = nuevoNumero;

            }

            // Reiniciar estado SUNAT
            if (comp != null)
            {
                comp.EnviadoSunat = false;
                comp.Estado = false;
                comp.RespuestaSunat = null;
                comp.TicketSunat = null;
                comp.FechaEnvio = null;
                comp.FechaRespuestaSunat = null;
                comp.Hash = string.Empty;
                comp.Xml = null;
            }

            await _context.SaveChangesAsync();

            var almacen = await _context.Almacens.FirstOrDefaultAsync(a => a.IdAlmacen == cab.IdAlmacen);
            if (almacen == null)
                return BadRequest("Almacén no encontrado.");

            var dpdParts = (almacen.Dpd ?? string.Empty).Split(new[] { '-', ',' }, StringSplitOptions.RemoveEmptyEntries);
            string distrito = dpdParts.Length > 0 ? dpdParts[0].Trim() : string.Empty;
            string provincia = dpdParts.Length > 1 ? dpdParts[1].Trim() : string.Empty;
            string departamento = dpdParts.Length > 2 ? dpdParts[2].Trim() : string.Empty;

            var detalles = await _context.ComprobanteDeVentaDetalles
                .Where(d => d.IdComprobante == cab.IdComprobante)
                .Select(d => new Models.SUNAT.DTOs.ComprobanteDetalleDTO
                {
                    Item = d.Item,
                    CodigoItem = d.IdArticulo,
                    DescripcionItem = d.Descripcion,
                    Cantidad = d.Cantidad,
                    PrecioUnitarioConIGV = d.Precio,
                    PrecioUnitarioSinIGV = cab.IdAlmacen == 1024 ? d.Precio : Math.Round(d.Precio / 1.18m, 2),
                    IGV = cab.IdAlmacen == 1024 ? 0m : Math.Round((d.Precio * d.Cantidad) - (d.Precio * d.Cantidad / 1.18m), 2)
                })
                .ToListAsync();

            var comprobante = new Models.SUNAT.DTOs.ComprobanteCabeceraDTO
            {
                IdComprobante = cab.IdComprobante,
                TipoDocumento = cab.IdTipoDocumento == 1 || cab.IdTipoDocumento == 5 ? "03" : "01",
                Serie = cab.Serie,
                Numero = cab.Numero,
                FechaEmision = cab.Fecha,
                HoraEmision = cab.Fecha.TimeOfDay,
                Moneda = "PEN",
                SubTotal = cab.SubTotal,
                Igv = cab.Igv,
                Total = cab.Total,
                MontoLetras = ConvertirMontoALetras(cab.Total, "PEN"),
                RucEmisor = almacen.Ruc ?? string.Empty,
                RazonSocialEmisor = almacen.RazonSocial ?? string.Empty,
                DireccionEmisor = almacen.Direccion ?? string.Empty,
                UbigeoEmisor = almacen.Ubigeo ?? string.Empty,
                DepartamentoEmisor = departamento,
                ProvinciaEmisor = provincia,
                DistritoEmisor = distrito,
                DocumentoCliente = cab.Dniruc ?? string.Empty,
                TipoDocumentoCliente = (cab.Dniruc != null && cab.Dniruc.Length == 11) ? "6" : "1",
                NombreCliente = cab.Nombre,
                DireccionCliente = cab.Direccion ?? string.Empty,
                Detalles = detalles
            };

            if (cab.IdAlmacen == 1024)
            {
                comprobante.Igv = 0m;
                comprobante.SubTotal = Math.Round(comprobante.Detalles.Sum(d => d.TotalSinIGV), 2);
                comprobante.Total = comprobante.SubTotal;
            }

            var resp = await _facturacionService.EnviarComprobante(comprobante);

            return resp.exito
                ? Ok(new { mensaje = resp.mensaje, numero = cab.Numero })
                : BadRequest(resp.mensaje);
        }

        private static string ConvertirMontoALetras(decimal monto, string moneda)
        {
            var enteros = (long)Math.Floor(monto);
            var decimales = (int)Math.Round((monto - enteros) * 100);

            string letras = NumeroALetras(enteros).ToUpper();
            var sufijo = moneda == "USD" ? "DOLARES" : "SOLES";

            return $"{letras} Y {decimales:D2}/100 {sufijo}";
        }
        private static int? TryObtenerIdMovimiento(string? origen)
        {
            if (string.IsNullOrWhiteSpace(origen))
            {
                return null;
            }

            const string marcador = "Nro:";
            var indice = origen.LastIndexOf(marcador, StringComparison.OrdinalIgnoreCase);
            if (indice < 0)
            {
                return null;
            }

            indice += marcador.Length;
            while (indice < origen.Length && char.IsWhiteSpace(origen[indice]))
            {
                indice++;
            }

            var fin = indice;
            while (fin < origen.Length && char.IsDigit(origen[fin]))
            {
                fin++;
            }

            if (fin == indice)
            {
                return null;
            }

            var segmento = origen[indice..fin];
            return int.TryParse(segmento, out var id) ? id : null;
        }

        private static string NumeroALetras(long numero)
        {
            if (numero == 0) return "cero";
            if (numero < 0) return "menos " + NumeroALetras(Math.Abs(numero));

            string[] unidades = { "", "uno", "dos", "tres", "cuatro", "cinco", "seis", "siete", "ocho", "nueve" };
            string[] decenas = { "", "diez", "veinte", "treinta", "cuarenta", "cincuenta", "sesenta", "setenta", "ochenta", "noventa" };
            string[] centenas = { "", "ciento", "doscientos", "trescientos", "cuatrocientos", "quinientos", "seiscientos", "setecientos", "ochocientos", "novecientos" };

            if (numero == 100) return "cien";

            string letras = "";

            if ((numero / 1000000) > 0)
            {
                letras += NumeroALetras(numero / 1000000) + ((numero / 1000000) == 1 ? " millón " : " millones ");
                numero %= 1000000;
            }

            if ((numero / 1000) > 0)
            {
                if ((numero / 1000) == 1)
                    letras += "mil ";
                else
                    letras += NumeroALetras(numero / 1000) + " mil ";
                numero %= 1000;
            }

            if ((numero / 100) > 0)
            {
                letras += centenas[numero / 100] + " ";
                numero %= 100;
            }

            if (numero > 0)
            {
                if (numero < 10)
                    letras += unidades[numero];
                else if (numero < 20)
                {
                    string[] especiales = { "diez", "once", "doce", "trece", "catorce", "quince", "dieciséis", "diecisiete", "dieciocho", "diecinueve" };
                    letras += especiales[numero - 10];
                }
                else
                {
                    letras += decenas[numero / 10];
                    if ((numero % 10) > 0)
                        letras += " y " + unidades[numero % 10];
                }
            }

            return letras.Trim();
        }

        private sealed class DistribucionState
        {
            public int IdAlmacen { get; set; }
            public string Almacen { get; set; } = string.Empty;
            public double PorcentajeDecimal { get; set; }
            public double RawAmount { get; set; }
            public int Cantidad { get; set; }
            public double FractionalPart => RawAmount - Math.Floor(RawAmount);
        }

        private sealed class VentaPorFamiliaEntry
        {
            public string FamiliaNormalized { get; set; } = string.Empty;
            public int IdAlmacen { get; set; }
            public int Total { get; set; }
        }

        private async Task<(List<DistribucionPorFamiliaDTO> Resultados, List<string> Errores)> CalcularDistribucionInterno(int almacenOrigen, CalculoDistribucionRequest request)
        {
            var errores = new List<string>();
            var resultados = new List<DistribucionPorFamiliaDTO>();
            var solicitudes = new Dictionary<string, (string Original, int Cantidad)>(StringComparer.OrdinalIgnoreCase);

            foreach (var familia in request.Familias)
            {
                if (string.IsNullOrWhiteSpace(familia?.Familia))
                    continue;

                var nombre = familia.Familia.Trim();
                if (string.IsNullOrEmpty(nombre))
                    continue;

                var cantidad = Math.Max(0, familia.Cantidad);
                var clave = nombre.ToUpperInvariant();
                solicitudes[clave] = (nombre, cantidad);
            }

            if (solicitudes.Count == 0)
            {
                errores.Add("No se encontraron familias válidas.");
                return (resultados, errores);
            }

            var familiasNormalizadas = solicitudes.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

            var destinos = await _context.Almacens
                .Where(a => a.Estado && a.IdAlmacen != almacenOrigen && a.EsTienda)
                .OrderBy(a => a.Nombre)
                .Select(a => new { a.IdAlmacen, a.Nombre })
                .ToListAsync();

            if (destinos.Count == 0)
            {
                errores.Add("No se encontraron almacenes destino activos.");
                return (resultados, errores);
            }

            var stockData = await (from s in _context.StockAlmacens.AsNoTracking()
                                   join a in _context.Articulos.AsNoTracking() on s.IdArticulo equals a.IdArticulo
                                   where s.IdAlmacen == almacenOrigen
                                         && !string.IsNullOrWhiteSpace(a.Familia)
                                         && familiasNormalizadas.Contains(a.Familia.ToUpper())
                                   group s by a.Familia.ToUpper() into g
                                   select new
                                   {
                                       FamiliaNormalized = g.Key,
                                       StockTotal = g.Sum(x => x.Stock)
                                   }).ToListAsync();
            var stockPorFamilia = stockData.ToDictionary(x => x.FamiliaNormalized, x => x.StockTotal);

            var lineaData = await _context.Articulos.AsNoTracking()
                .Where(a => !string.IsNullOrWhiteSpace(a.Familia) && familiasNormalizadas.Contains(a.Familia.ToUpper()))
                .GroupBy(a => a.Familia.ToUpper())
                .Select(g => new
                {
                    FamiliaNormalized = g.Key,
                    Linea = g.Select(a => a.Linea).FirstOrDefault() ?? string.Empty
                })
                .ToListAsync();
            var lineaPorFamilia = lineaData.ToDictionary(x => x.FamiliaNormalized, x => x.Linea);

            var fechaFin = DateTime.Now;
            var fechaInicio = fechaFin.AddMonths(-5);
            var destinosIds = destinos.Select(d => d.IdAlmacen).ToList();

            var ventasRaw = await (from d in _context.ComprobanteDeVentaDetalles.AsNoTracking()
                                   join c in _context.ComprobanteDeVentaCabeceras.AsNoTracking() on d.IdComprobante equals c.IdComprobante
                                   join a in _context.Articulos.AsNoTracking() on d.IdArticulo equals a.IdArticulo
                                   where c.Fecha >= fechaInicio
                                         && c.Fecha <= fechaFin
                                         && c.Estado == "E"
                                         && destinosIds.Contains(c.IdAlmacen)
                                         && !string.IsNullOrWhiteSpace(a.Familia)
                                         && familiasNormalizadas.Contains(a.Familia.ToUpper())
                                   group new { d.Cantidad, c.IdAlmacen, FamiliaNormalized = a.Familia.ToUpper() }
                                   by new { FamiliaNormalized = a.Familia.ToUpper(), c.IdAlmacen } into g
                                   select new VentaPorFamiliaEntry
                                   {
                                       FamiliaNormalized = g.Key.FamiliaNormalized,
                                       IdAlmacen = g.Key.IdAlmacen,
                                       Total = g.Sum(x => x.Cantidad)
                                   }).ToListAsync();

            var ventasPorFamilia = ventasRaw
                .GroupBy(x => x.FamiliaNormalized)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            foreach (var solicitud in solicitudes.OrderBy(k => k.Value.Original))
            {
                var cantidadSolicitada = solicitud.Value.Cantidad;
                var stockDisponible = stockPorFamilia.TryGetValue(solicitud.Key, out var stock) ? stock : 0;

                if (cantidadSolicitada > stockDisponible)
                {
                    errores.Add($"Te pasaste la cantidad de stock de la familia {solicitud.Value.Original}, stock disponible: {stockDisponible}.");
                }
            }

            if (errores.Any())
            {
                return (resultados, errores);
            }

            foreach (var solicitud in solicitudes.OrderBy(k => k.Value.Original))
            {
                var cantidadSolicitada = solicitud.Value.Cantidad;
                var stockDisponible = stockPorFamilia.TryGetValue(solicitud.Key, out var stock) ? stock : 0;
                var linea = lineaPorFamilia.TryGetValue(solicitud.Key, out var valorLinea) ? valorLinea : string.Empty;

                ventasPorFamilia.TryGetValue(solicitud.Key, out var ventasFamilia);
                ventasFamilia ??= new List<VentaPorFamiliaEntry>();

                var totalVentas = ventasFamilia.Sum(v => (double)v.Total);
                var ventasPorAlmacen = ventasFamilia.ToDictionary(v => v.IdAlmacen, v => v.Total);

                var estados = destinos
                    .Select(dest =>
                    {
                        ventasPorAlmacen.TryGetValue(dest.IdAlmacen, out var vendidos);
                        var porcentaje = totalVentas > 0 ? vendidos / totalVentas : 1.0 / destinos.Count;
                        var raw = cantidadSolicitada * porcentaje;
                        return new DistribucionState
                        {
                            IdAlmacen = dest.IdAlmacen,
                            Almacen = dest.Nombre,
                            PorcentajeDecimal = porcentaje,
                            RawAmount = raw,
                            Cantidad = (int)Math.Floor(raw)
                        };
                    })
                    .ToList();

                var asignados = estados.Sum(e => e.Cantidad);
                var restante = cantidadSolicitada - asignados;
                if (restante > 0)
                {
                    foreach (var estado in estados.OrderByDescending(e => e.FractionalPart).ThenByDescending(e => e.RawAmount))
                    {
                        if (restante <= 0)
                            break;
                        estado.Cantidad++;
                        restante--;
                    }
                }

                var destinosResultado = estados
                    .Select(e => new DistribucionAlmacenDTO
                    {
                        IdAlmacen = e.IdAlmacen,
                        Almacen = e.Almacen,
                        Porcentaje = Math.Round(e.PorcentajeDecimal * 100, 2),
                        Cantidad = e.Cantidad
                    })
                    .ToList();

                resultados.Add(new DistribucionPorFamiliaDTO
                {
                    Familia = solicitud.Value.Original,
                    Linea = linea,
                    StockDisponible = stockDisponible,
                    CantidadSolicitada = cantidadSolicitada,
                    Destinos = destinosResultado
                });
            }

            return (resultados, errores);
        }

        private static XLWorkbook CrearLibroCalculoDistribucion(List<DistribucionPorFamiliaDTO> familias)
        {
            var workbook = new XLWorkbook();
            var hojasExistentes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var grupos = familias
                .GroupBy(f => string.IsNullOrWhiteSpace(f.Linea) ? "Sin Línea" : f.Linea.Trim(), StringComparer.OrdinalIgnoreCase);

            foreach (var grupo in grupos)
            {
                var nombreHoja = ConstruirNombreHoja(grupo.Key, hojasExistentes);
                var hoja = workbook.Worksheets.Add(nombreHoja);
                var fila = 1;

                foreach (var familia in grupo)
                {
                    var columnas = Math.Max(familia.Destinos.Count, 1);
                    hoja.Cell(fila, 1).Value = $"Familia: {familia.Familia}";
                    hoja.Range(fila, 1, fila, columnas).Merge();
                    fila++;

                    var columnasInfo = Math.Max(columnas, 2);
                    hoja.Cell(fila, 1).Value = $"Stock principal: {familia.StockDisponible}";
                    hoja.Cell(fila, 2).Value = $"Cantidad solicitada: {familia.CantidadSolicitada}";
                    hoja.Range(fila, 2, fila, columnasInfo).Merge();
                    fila++;

                    for (var index = 0; index < familia.Destinos.Count; index++)
                    {
                        hoja.Cell(fila, index + 1).Value = familia.Destinos[index].Almacen;
                    }
                    fila++;

                    for (var index = 0; index < familia.Destinos.Count; index++)
                    {
                        hoja.Cell(fila, index + 1).Value = familia.Destinos[index].Cantidad;
                    }
                    fila += 2;
                }

                hoja.Columns().AdjustToContents();
            }

            return workbook;
        }

        private static string ConstruirNombreHoja(string linea, HashSet<string> existentes)
        {
            var valor = string.IsNullOrWhiteSpace(linea) ? "Sin Línea" : linea;
            var invalido = new[] { '/', '\\', '*', '[', ']', ':', '?' };

            foreach (var caracter in invalido)
            {
                valor = valor.Replace(caracter, '-');
            }

            if (valor.Length > 31)
            {
                valor = valor.Substring(0, 31);
            }

            var nombreBase = valor;
            var contador = 1;
            while (existentes.Contains(valor))
            {
                var sufijo = $"_{contador++}";
                var permitido = 31 - sufijo.Length;
                var truncado = nombreBase.Length > permitido ? nombreBase.Substring(0, permitido) : nombreBase;
                valor = $"{truncado}{sufijo}";
            }

            existentes.Add(valor);
            return valor;
        }

        private async Task<int?> ObtenerAlmacenUsuarioAsync()
        {
            var userIdClaim = User.FindFirst("userId")?.Value;
            if (!int.TryParse(userIdClaim, out var userId))
            {
                return null;
            }

            return await _context.Usuarios
                .Where(u => u.IdUsuario == userId)
                .Select(u => u.IdPersonalNavigation != null ? (int?)u.IdPersonalNavigation.IdAlmacen : null)
                .FirstOrDefaultAsync();
        }

        // Endpoint temporal para debuggear claims
        [HttpGet("debug-claims")]
        [Authorize]
        public IActionResult DebugClaims()
        {
            var claims = User.Claims.Select(c => new { c.Type, c.Value }).ToList();
            return Ok(claims);
        }

        // Endpoints para manejo de metas diarias usando tabla Configuracion
        [HttpGet("meta-diaria")]
        [Authorize]
        public async Task<ActionResult<decimal>> ObtenerMetaDiaria([FromQuery] int idAlmacen, [FromQuery] DateOnly fecha)
        {
            try
            {
                var clave = $"META_DIARIA_{idAlmacen}_{fecha:yyyyMMdd}";
                var configuracion = await _context.Configuracions
                    .FirstOrDefaultAsync(c => c.Configuracion1 == clave);

                if (configuracion != null && decimal.TryParse(configuracion.Valor, out var meta))
                {
                    return Ok(meta);
                }

                return Ok(0m); // Meta predeterminada si no existe
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error al obtener meta diaria: {ex.Message}");
            }
        }

        [HttpPost("meta-diaria")]
        [Authorize]
        public async Task<IActionResult> GuardarMetaDiaria([FromBody] MetaDiariaRequest request)
        {
            try
            {
                var cargo = User.FindFirst("Cargo")?.Value;
                var idUsuarioClaim = User.FindFirst("IdUsuario")?.Value ?? User.FindFirst("UserId")?.Value ?? "0";

                if (!int.TryParse(idUsuarioClaim, out var idUsuario))
                {
                    return Unauthorized("Usuario no válido - ID de usuario no encontrado");
                }

                if (string.IsNullOrEmpty(cargo))
                {
                    return Unauthorized("Usuario no válido - Cargo no encontrado");
                }

                var clave = $"META_DIARIA_{request.IdAlmacen}_{request.Fecha:yyyyMMdd}";

                // Verificar si ya existe una configuración para esta meta
                var configuracionExistente = await _context.Configuracions
                    .FirstOrDefaultAsync(c => c.Configuracion1 == clave);

                if (configuracionExistente != null)
                {
                    // Actualizar meta existente
                    configuracionExistente.Valor = request.Meta.ToString("F2");
                    configuracionExistente.Descripcion = $"Meta diaria para almacén {request.IdAlmacen} - {request.Fecha:dd/MM/yyyy} - Usuario: {idUsuario}";
                }
                else
                {
                    // Crear nueva configuración
                    var nuevaConfiguracion = new Configuracion
                    {
                        Configuracion1 = clave,
                        Valor = request.Meta.ToString("F2"),
                        Descripcion = $"Meta diaria para almacén {request.IdAlmacen} - {request.Fecha:dd/MM/yyyy} - Usuario: {idUsuario}"
                    };

                    _context.Configuracions.Add(nuevaConfiguracion);
                }

                await _context.SaveChangesAsync();
                return Ok("Meta guardada exitosamente");
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error al guardar meta diaria: {ex.Message}");
            }
        }

        [HttpPost("meta-diaria-multiple")]
        [Authorize]
        public async Task<IActionResult> GuardarMetaDiariaMultiple([FromBody] MetaDiariaMultipleRequest request)
        {
            try
            {
                var cargo = User.FindFirst("Cargo")?.Value;
                var idUsuarioClaim = User.FindFirst("IdUsuario")?.Value ?? User.FindFirst("UserId")?.Value ?? "0";

                if (!int.TryParse(idUsuarioClaim, out var idUsuario))
                {
                    return Unauthorized("Usuario no válido - ID de usuario no encontrado");
                }

                if (string.IsNullOrEmpty(cargo))
                {
                    return Unauthorized("Usuario no válido - Cargo no encontrado");
                }

                if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
                {
                    return Forbid("Solo los administradores pueden establecer metas para múltiples almacenes");
                }

                foreach (var idAlmacen in request.IdAlmacenes)
                {
                    var clave = $"META_DIARIA_{idAlmacen}_{request.Fecha:yyyyMMdd}";

                    // Verificar si ya existe una configuración para esta meta
                    var configuracionExistente = await _context.Configuracions
                        .FirstOrDefaultAsync(c => c.Configuracion1 == clave);

                    if (configuracionExistente != null)
                    {
                        // Actualizar meta existente
                        configuracionExistente.Valor = request.Meta.ToString("F2");
                        configuracionExistente.Descripcion = $"Meta diaria para almacén {idAlmacen} - {request.Fecha:dd/MM/yyyy} - Usuario: {idUsuario}";
                    }
                    else
                    {
                        // Crear nueva configuración
                        var nuevaConfiguracion = new Configuracion
                        {
                            Configuracion1 = clave,
                            Valor = request.Meta.ToString("F2"),
                            Descripcion = $"Meta diaria para almacén {idAlmacen} - {request.Fecha:dd/MM/yyyy} - Usuario: {idUsuario}"
                        };

                        _context.Configuracions.Add(nuevaConfiguracion);
                    }
                }

                await _context.SaveChangesAsync();
                return Ok($"Meta guardada exitosamente para {request.IdAlmacenes.Length} almacenes");
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error al guardar metas diarias: {ex.Message}");
            }
        }

        [HttpGet("metas-diarias")]
        [Authorize]
        public async Task<ActionResult<List<MetaDiariaResponse>>> ObtenerMetasDiarias([FromQuery] DateOnly fecha, [FromQuery] int? idAlmacen = null)
        {
            try
            {
                var cargo = User.FindFirst("Cargo")?.Value;
                var idAlmacenUsuario = User.FindFirst("IdAlmacen")?.Value;

                var fechaStr = fecha.ToString("yyyyMMdd");
                var configuraciones = await _context.Configuracions
                    .Where(c => c.Configuracion1.StartsWith("META_DIARIA_") && c.Configuracion1.EndsWith($"_{fechaStr}"))
                    .ToListAsync();

                var metas = new List<MetaDiariaResponse>();

                foreach (var config in configuraciones)
                {
                    // Extraer ID de almacén de la clave: META_DIARIA_{idAlmacen}_{fecha}
                    var partes = config.Configuracion1.Split('_');
                    if (partes.Length >= 3 && int.TryParse(partes[2], out var idAlm))
                    {
                        // Si no es administrador, solo puede ver su almacén
                        if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
                        {
                            if (int.TryParse(idAlmacenUsuario, out var idAlmUsuario) && idAlm != idAlmUsuario)
                            {
                                continue;
                            }
                        }
                        else if (idAlmacen.HasValue && idAlm != idAlmacen.Value)
                        {
                            continue;
                        }

                        if (decimal.TryParse(config.Valor, out var meta))
                        {
                            metas.Add(new MetaDiariaResponse
                            {
                                IdAlmacen = idAlm,
                                Fecha = fecha,
                                Meta = meta,
                                Descripcion = config.Descripcion ?? string.Empty
                            });
                        }
                    }
                }

                return Ok(metas);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error al obtener metas diarias: {ex.Message}");
            }
        }

        [HttpGet("meta-diaria-plantilla")]
        [Authorize]
        public async Task<IActionResult> DescargarPlantillaMetaDiaria([FromQuery] DateOnly fecha)
        {
            var cargo = User.FindFirst("Cargo")?.Value;
            if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
            {
                return StatusCode(StatusCodes.Status403Forbidden, "Solo los administradores pueden descargar la plantilla de cuotas.");
            }

            var almacenes = await ObtenerAlmacenesParaCuotasAsync();
            var fechaStr = fecha.ToString("yyyyMMdd");
            var claves = almacenes.Select(a => $"META_DIARIA_{a.IdAlmacen}_{fechaStr}").ToList();

            var configuraciones = await _context.Configuracions
                .AsNoTracking()
                .Where(c => claves.Contains(c.Configuracion1))
                .ToListAsync();

            var metasConfig = new Dictionary<int, decimal>();
            foreach (var config in configuraciones)
            {
                var partes = config.Configuracion1.Split('_');
                if (partes.Length >= 3 && int.TryParse(partes[2], out var idAlm) &&
                    (decimal.TryParse(config.Valor, NumberStyles.Any, CultureInfo.InvariantCulture, out var meta) ||
                     decimal.TryParse(config.Valor, NumberStyles.Any, CultureInfo.GetCultureInfo("es-PE"), out meta)))
                {
                    metasConfig[idAlm] = meta;
                }
            }

            var idsAlmacen = almacenes.Select(a => a.IdAlmacen).ToList();
            var metasTabla = await _context.AlmacenMetaVentasDiarias.AsNoTracking()
                .Where(m => m.Fecha == fecha && idsAlmacen.Contains(m.IdAlmacen))
                .ToDictionaryAsync(m => m.IdAlmacen, m => m.MetaMontoDiario);

            using var workbook = new XLWorkbook();
            var hoja = workbook.Worksheets.Add("Cuotas");

            hoja.Cell(1, 1).Value = "Fecha";
            hoja.Cell(1, 2).Value = "IdAlmacen";
            hoja.Cell(1, 3).Value = "Tienda";
            hoja.Cell(1, 4).Value = "Cuota";

            var headerRange = hoja.Range(1, 1, 1, 4);
            headerRange.Style.Font.SetBold();
            headerRange.Style.Fill.BackgroundColor = XLColor.FromArgb(198, 239, 206);
            headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            var fila = 2;
            foreach (var almacen in almacenes)
            {
                hoja.Cell(fila, 1).Value = fecha.ToDateTime(TimeOnly.MinValue);
                hoja.Cell(fila, 1).Style.DateFormat.Format = "dd/MM/yyyy";
                hoja.Cell(fila, 2).Value = almacen.IdAlmacen;
                hoja.Cell(fila, 3).Value = almacen.Nombre;

                if (metasConfig.TryGetValue(almacen.IdAlmacen, out var metaConfig))
                {
                    hoja.Cell(fila, 4).Value = metaConfig;
                }
                else if (metasTabla.TryGetValue(almacen.IdAlmacen, out var metaTabla))
                {
                    hoja.Cell(fila, 4).Value = metaTabla;
                }
                else
                {
                    hoja.Cell(fila, 4).Value = 0m;
                }

                hoja.Cell(fila, 4).Style.NumberFormat.Format = "#,##0.00";
                fila++;
            }

            hoja.Column(1).Width = 14;
            hoja.Column(2).Width = 14;
            hoja.Column(3).Width = 36;
            hoja.Column(4).Width = 16;
            hoja.SheetView.FreezeRows(1);

            var instrucciones = workbook.Worksheets.Add("Instrucciones");
            instrucciones.Cell(1, 1).Value = "Cómo cargar cuotas por tienda";
            instrucciones.Cell(1, 1).Style.Font.SetBold();
            instrucciones.Cell(1, 1).Style.Font.FontSize = 14;
            instrucciones.Cell(3, 1).Value = "1. Complete una fila por tienda. Cada tienda puede tener una cuota distinta.";
            instrucciones.Cell(4, 1).Value = "2. No cambie el IdAlmacen. Puede identificar la tienda por ese código o por el nombre.";
            instrucciones.Cell(5, 1).Value = "3. La columna Cuota es el monto diario en soles (sin el símbolo S/).";
            instrucciones.Cell(6, 1).Value = "4. Si deja Fecha vacía, se usará la fecha seleccionada en el reporte.";
            instrucciones.Cell(7, 1).Value = "5. Guarde el archivo y use Importar Excel en Avance de Ventas por Hora.";
            instrucciones.Column(1).Width = 110;

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);

            var fileName = $"Plantilla_Cuotas_{fecha:yyyyMMdd}.xlsx";
            return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }

        [HttpPost("meta-diaria-importar")]
        [Authorize]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(5_000_000)]
        // IFormFile sin [FromForm]: Swagger falla si se mezcla [FromForm] IFormFile + [FromQuery].
        public async Task<IActionResult> ImportarMetaDiariaExcel(IFormFile? archivo, [FromQuery] DateOnly fecha)
        {
            var cargo = User.FindFirst("Cargo")?.Value;
            var idUsuarioClaim = User.FindFirst("IdUsuario")?.Value ?? User.FindFirst("UserId")?.Value ?? User.FindFirst("userId")?.Value ?? "0";

            if (!int.TryParse(idUsuarioClaim, out var idUsuario))
            {
                return Unauthorized("Usuario no válido.");
            }

            if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
            {
                return StatusCode(StatusCodes.Status403Forbidden, "Solo los administradores pueden importar cuotas.");
            }

            if (archivo == null || archivo.Length == 0)
            {
                return BadRequest("Debe seleccionar un archivo Excel.");
            }

            var extension = Path.GetExtension(archivo.FileName);
            if (!string.Equals(extension, ".xlsx", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest("El archivo debe ser Excel (.xlsx). Descargue la plantilla si no tiene el formato.");
            }

            var resultado = new MetaDiariaImportResultDTO();
            var almacenes = await ObtenerAlmacenesParaCuotasAsync();
            var porId = almacenes.ToDictionary(a => a.IdAlmacen);
            var porNombre = almacenes
                .GroupBy(a => NormalizarNombreAlmacen(a.Nombre))
                .Where(g => !string.IsNullOrEmpty(g.Key))
                .ToDictionary(g => g.Key, g => g.First());

            try
            {
                using var stream = new MemoryStream();
                await archivo.CopyToAsync(stream);
                stream.Position = 0;
                using var workbook = new XLWorkbook(stream);
                var hoja = workbook.Worksheets.FirstOrDefault();
                if (hoja == null)
                {
                    return BadRequest("El archivo no contiene hojas.");
                }

                var used = hoja.RangeUsed();
                if (used == null)
                {
                    return BadRequest("El archivo está vacío.");
                }

                var primeraFila = used.FirstRow().RowNumber();
                var ultimaFila = used.LastRow().RowNumber();
                var ultimaColumna = used.LastColumn().ColumnNumber();

                var colFecha = 0;
                var colIdAlmacen = 0;
                var colTienda = 0;
                var colCuota = 0;
                DetectarColumnasCuotas(hoja, primeraFila, ultimaColumna, ref colFecha, ref colIdAlmacen, ref colTienda, ref colCuota);

                var filaInicio = primeraFila;
                if (colFecha > 0 || colIdAlmacen > 0 || colTienda > 0 || colCuota > 0)
                {
                    filaInicio = primeraFila + 1;
                }
                else
                {
                    colFecha = 1;
                    colIdAlmacen = 2;
                    colTienda = 3;
                    colCuota = 4;
                    filaInicio = primeraFila + 1;
                }

                if (colCuota == 0 || (colIdAlmacen == 0 && colTienda == 0))
                {
                    return BadRequest("No se encontraron las columnas requeridas. Use la plantilla: Fecha, IdAlmacen, Tienda, Cuota.");
                }

                for (var fila = filaInicio; fila <= ultimaFila; fila++)
                {
                    var fechaFila = fecha;
                    if (colFecha > 0 && !TryObtenerFechaCelda(hoja.Cell(fila, colFecha), fecha, out fechaFila))
                    {
                        resultado.Errores.Add($"Fila {fila}: fecha inválida.");
                        resultado.Omitidas++;
                        continue;
                    }

                    Almacen? almacen = null;
                    if (colIdAlmacen > 0)
                    {
                        var celdaId = hoja.Cell(fila, colIdAlmacen);
                        if (celdaId.TryGetValue(out int idNumerico) && porId.TryGetValue(idNumerico, out var porCodigoNum))
                        {
                            almacen = porCodigoNum;
                        }
                        else if (celdaId.TryGetValue(out double idDecimal) &&
                                 porId.TryGetValue(Convert.ToInt32(idDecimal), out var porCodigoDec))
                        {
                            almacen = porCodigoDec;
                        }
                        else
                        {
                            var idTexto = celdaId.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(idTexto) &&
                                int.TryParse(idTexto, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idAlm) &&
                                porId.TryGetValue(idAlm, out var porCodigo))
                            {
                                almacen = porCodigo;
                            }
                        }
                    }

                    if (almacen == null && colTienda > 0)
                    {
                        var nombre = hoja.Cell(fila, colTienda).GetString()?.Trim();
                        var nombreNorm = NormalizarNombreAlmacen(nombre);
                        if (!string.IsNullOrEmpty(nombreNorm) && porNombre.TryGetValue(nombreNorm, out var porNom))
                        {
                            almacen = porNom;
                        }
                    }

                    if (almacen == null)
                    {
                        var identificador = colTienda > 0
                            ? hoja.Cell(fila, colTienda).GetString()
                            : hoja.Cell(fila, colIdAlmacen).GetString();
                        if (string.IsNullOrWhiteSpace(identificador))
                        {
                            resultado.Omitidas++;
                            continue;
                        }

                        resultado.Errores.Add($"Fila {fila}: no se encontró la tienda '{identificador.Trim()}'.");
                        resultado.Omitidas++;
                        continue;
                    }

                    if (!TryObtenerDecimalCelda(hoja.Cell(fila, colCuota), out var cuota) || cuota <= 0)
                    {
                        resultado.Advertencias.Add($"Fila {fila} ({almacen.Nombre}): cuota vacía o inválida, se omitió.");
                        resultado.Omitidas++;
                        continue;
                    }

                    await UpsertMetaDiariaAsync(almacen.IdAlmacen, fechaFila, cuota, idUsuario);
                    resultado.Importadas++;
                }

                await _context.SaveChangesAsync();
                return Ok(resultado);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error al importar el Excel: {ex.Message}");
            }
        }

        private async Task<List<Almacen>> ObtenerAlmacenesParaCuotasAsync()
        {
            var almacenes = await _context.Almacens
                .AsNoTracking()
                .Where(a => a.Estado)
                .OrderBy(a => a.Nombre)
                .ToListAsync();

            return almacenes
                .Where(a => !string.Equals(a.Nombre, "PRINCIPAL", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        private async Task UpsertMetaDiariaAsync(int idAlmacen, DateOnly fecha, decimal meta, int idUsuario)
        {
            var clave = $"META_DIARIA_{idAlmacen}_{fecha:yyyyMMdd}";
            var configuracion = _context.Configuracions.Local
                .FirstOrDefault(c => c.Configuracion1 == clave)
                ?? await _context.Configuracions
                    .FirstOrDefaultAsync(c => c.Configuracion1 == clave);

            var valor = meta.ToString("F2", CultureInfo.InvariantCulture);
            var descripcion = $"Meta diaria para almacén {idAlmacen} - {fecha:dd/MM/yyyy} - Usuario: {idUsuario}";

            if (configuracion != null)
            {
                configuracion.Valor = valor;
                configuracion.Descripcion = descripcion;
            }
            else
            {
                _context.Configuracions.Add(new Configuracion
                {
                    Configuracion1 = clave,
                    Valor = valor,
                    Descripcion = descripcion
                });
            }

            var filaTabla = _context.AlmacenMetaVentasDiarias.Local
                .FirstOrDefault(m => m.IdAlmacen == idAlmacen && m.Fecha == fecha)
                ?? await _context.AlmacenMetaVentasDiarias
                    .FirstOrDefaultAsync(m => m.IdAlmacen == idAlmacen && m.Fecha == fecha);
            if (filaTabla == null)
            {
                _context.AlmacenMetaVentasDiarias.Add(new AlmacenMetaVentasDiaria
                {
                    IdAlmacen = idAlmacen,
                    Fecha = fecha,
                    MetaMontoDiario = meta
                });
            }
            else
            {
                filaTabla.MetaMontoDiario = meta;
            }
        }

        private static void DetectarColumnasCuotas(
            IXLWorksheet hoja,
            int filaEncabezado,
            int ultimaColumna,
            ref int colFecha,
            ref int colIdAlmacen,
            ref int colTienda,
            ref int colCuota)
        {
            for (var col = 1; col <= ultimaColumna; col++)
            {
                var encabezado = NormalizarEncabezado(hoja.Cell(filaEncabezado, col).GetString());
                if (string.IsNullOrEmpty(encabezado))
                {
                    continue;
                }

                if (colFecha == 0 && (encabezado is "fecha" or "date"))
                {
                    colFecha = col;
                }
                else if (colIdAlmacen == 0 && (encabezado is "idalmacen" or "id" or "codigo" or "codigoalmacen" or "codalmacen"))
                {
                    colIdAlmacen = col;
                }
                else if (colTienda == 0 && (encabezado is "tienda" or "almacen" or "nombrealmacen" or "nombre" or "nombretienda"))
                {
                    colTienda = col;
                }
                else if (colCuota == 0 && (encabezado is "cuota" or "meta" or "metadiaria" or "cuotadiaria" or "metamontodiario" or "cuota(s/)"))
                {
                    colCuota = col;
                }
            }
        }

        private static bool TryObtenerFechaCelda(IXLCell cell, DateOnly fechaPredeterminada, out DateOnly fecha)
        {
            fecha = fechaPredeterminada;
            if (cell.IsEmpty())
            {
                return true;
            }

            if (cell.TryGetValue(out DateTime fechaDt))
            {
                fecha = DateOnly.FromDateTime(fechaDt.Date);
                return true;
            }

            if (cell.TryGetValue(out double oaDate) && oaDate > 20000)
            {
                try
                {
                    fecha = DateOnly.FromDateTime(DateTime.FromOADate(oaDate).Date);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            var texto = cell.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(texto))
            {
                return true;
            }

            var formatos = new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy", "d-M-yyyy", "dd/MM/yy" };
            if (DateTime.TryParseExact(texto, formatos, CultureInfo.GetCultureInfo("es-PE"), DateTimeStyles.None, out var parsed) ||
                DateTime.TryParse(texto, CultureInfo.GetCultureInfo("es-PE"), DateTimeStyles.None, out parsed) ||
                DateTime.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
            {
                fecha = DateOnly.FromDateTime(parsed.Date);
                return true;
            }

            return false;
        }

        private static bool TryObtenerDecimalCelda(IXLCell cell, out decimal valor)
        {
            valor = 0m;
            if (cell.IsEmpty())
            {
                return false;
            }

            if (cell.TryGetValue(out decimal decimalVal))
            {
                valor = decimalVal;
                return true;
            }

            if (cell.TryGetValue(out double doubleVal))
            {
                valor = Convert.ToDecimal(doubleVal);
                return true;
            }

            var texto = cell.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(texto))
            {
                return false;
            }

            texto = texto.Replace("S/", "", StringComparison.OrdinalIgnoreCase)
                .Replace("s/.", "", StringComparison.OrdinalIgnoreCase)
                .Replace(" ", "")
                .Trim();

            return decimal.TryParse(texto, NumberStyles.Number, CultureInfo.GetCultureInfo("es-PE"), out valor) ||
                   decimal.TryParse(texto, NumberStyles.Number, CultureInfo.InvariantCulture, out valor);
        }

        private static string NormalizarEncabezado(string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor))
            {
                return string.Empty;
            }

            var texto = valor.Trim().ToLowerInvariant();
            var sb = new StringBuilder(texto.Length);
            foreach (var c in texto.Normalize(NormalizationForm.FormD))
            {
                var categoria = CharUnicodeInfo.GetUnicodeCategory(c);
                if (categoria == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }

                if (char.IsLetterOrDigit(c) || c is '(' or ')' or '/')
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private static string NormalizarNombreAlmacen(string? nombre)
        {
            if (string.IsNullOrWhiteSpace(nombre))
            {
                return string.Empty;
            }

            var texto = nombre.Trim().ToLowerInvariant();
            var sb = new StringBuilder(texto.Length);
            var espacio = false;
            foreach (var c in texto.Normalize(NormalizationForm.FormD))
            {
                var categoria = CharUnicodeInfo.GetUnicodeCategory(c);
                if (categoria == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }

                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(c);
                    espacio = false;
                }
                else if (!espacio)
                {
                    espacio = true;
                }
            }

            return sb.ToString();
        }

        private async Task<HashSet<int>> ObtenerIdsAlmacenesActivosAsync()
        {
            return (await _context.Almacens
                .AsNoTracking()
                .Where(a => a.Estado)
                .Select(a => a.IdAlmacen)
                .ToListAsync())
                .ToHashSet();
        }
    }

    // DTOs para las metas
    public class MetaDiariaRequest
    {
        public int IdAlmacen { get; set; }
        public DateOnly Fecha { get; set; }
        public decimal Meta { get; set; }
    }

    public class MetaDiariaMultipleRequest
    {
        public int[] IdAlmacenes { get; set; } = Array.Empty<int>();
        public DateOnly Fecha { get; set; }
        public decimal Meta { get; set; }
    }

    public class MetaDiariaResponse
    {
        public int IdAlmacen { get; set; }
        public DateOnly Fecha { get; set; }
        public decimal Meta { get; set; }
        public string Descripcion { get; set; } = string.Empty;
    }
}