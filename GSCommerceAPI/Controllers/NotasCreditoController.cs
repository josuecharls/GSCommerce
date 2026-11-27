using GSCommerce.Client.Models;
using GSCommerceAPI.Data;
using GSCommerceAPI.Helpers;
using GSCommerceAPI.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GSCommerceAPI.Services.SUNAT;
using QuestPDF.Fluent;
using System.Linq;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using System;

namespace GSCommerceAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class NotasCreditoController : ControllerBase
    {
        private readonly SyscharlesContext _context;
        private readonly IFacturacionElectronicaService _facturacion;

        public NotasCreditoController(SyscharlesContext context, IFacturacionElectronicaService facturacion)
        {
            _context = context;
            _facturacion = facturacion;
        }

        [HttpPost("emitir/{tipo}")]
        [Authorize]
        public async Task<IActionResult> EmitirNotaCredito(string tipo, [FromBody] NotaCreditoRegistroDTO dto)
        {
            if (dto == null || dto.Cabecera == null || dto.Detalles == null)
                return BadRequest("Datos incompletos.");

            dto.Detalles = dto.Detalles.Where(d => d.Cantidad > 0).ToList();
            if (!dto.Detalles.Any())
                return BadRequest("Debe seleccionar al menos un ítem.");

            var comprobante = await _context.ComprobanteDeVentaCabeceras
                .FirstOrDefaultAsync(c => c.IdComprobante == dto.IdComprobanteOriginal);

            if (comprobante == null)
                return BadRequest("Comprobante original no encontrado.");

            // Verificar estado SUNAT del comprobante (solo para documentos que se envían a SUNAT, no TICKET)
            if (comprobante.IdTipoDocumento != 4) // 4 = TICKET
            {
                var estadoSunat = await _context.Comprobantes
                    .Where(c => c.IdComprobante == dto.IdComprobanteOriginal)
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

                // Solo permitir NC si el comprobante fue ACEPTADO por SUNAT
                if (estadoSunatDescripcion != "ACEPTADO")
                {
                    var tipoDoc = await _context.TipoDocumentoVenta
                        .Where(t => t.IdTipoDocumentoVenta == comprobante.IdTipoDocumento)
                        .Select(t => t.Descripcion)
                        .FirstOrDefaultAsync() ?? "COMPROBANTE";
                    return BadRequest($"{tipoDoc} no emitida, no puede hacer Nota De Crédito.");
                }
            }

            var userIdClaim = User.FindFirst("userId")?.Value;
            if (!int.TryParse(userIdClaim, out var userId))
                return BadRequest("Usuario no válido.");

            if (!ContadorCentralHelper.PuedeEmitirNcMultiAlmacen(userId))
            {
                var userAlmacen = await _context.Usuarios
                    .Where(u => u.IdUsuario == userId)
                    .Select(u => u.IdPersonalNavigation != null ? (int?)u.IdPersonalNavigation.IdAlmacen : null)
                    .FirstOrDefaultAsync();

                if (!userAlmacen.HasValue || comprobante.IdAlmacen != userAlmacen.Value)
                    return BadRequest("No puede generar una nota de crédito de un almacén al que no pertenece.");
            }

            dto.Cabecera.IdAlmacen = comprobante.IdAlmacen;

            if (!string.IsNullOrEmpty(comprobante.GeneroNc))
                return BadRequest("El comprobante ya tiene una nota de crédito generada.");

            if (string.Equals(dto.Cabecera.IdMotivo, "01", StringComparison.Ordinal) &&
                DateOnly.FromDateTime(comprobante.Fecha) == DateOnly.FromDateTime(DateTime.Now))
            {
                return BadRequest("La devolución total solo puede emitirse para boletas de días anteriores.");
            }

            if (string.Equals(dto.Cabecera.IdMotivo, "09", StringComparison.Ordinal) &&
                !PuedeEmitirAnulacionOperacion(comprobante.Fecha, User.FindFirst("Cargo")?.Value))
            {
                return BadRequest("La anulación de operación solo puede emitirse para boletas del mismo día. Los administradores pueden emitirla hasta el día siguiente.");
            }

            var tipoLower = tipo.ToLowerInvariant();
            bool enviarSunat;
            switch (tipoLower)
            {
                case "electronica":
                    enviarSunat = true;
                    if (comprobante.IdTipoDocumento != 1 && comprobante.IdTipoDocumento != 2)
                        return BadRequest("Solo se permite nota de crédito electrónica para boletas o facturas.");
                    break;
                case "manual":
                    enviarSunat = true;
                    if (comprobante.IdTipoDocumento != 5)
                        return BadRequest("Solo se permite nota de crédito manual para boletas M.");
                    break;
                case "interna":
                    enviarSunat = false;
                    if (comprobante.IdTipoDocumento != 4)
                        return BadRequest("La nota de crédito interna solo aplica a tickets.");
                    break;
                default:
                    return BadRequest("Tipo de nota de crédito no válido.");
            }

            using var transaction = await _context.Database.BeginTransactionAsync();

            try
            {
                var lineasOriginales = await _context.ComprobanteDeVentaDetalles
                    .Where(c => c.IdComprobante == dto.IdComprobanteOriginal)
                    .Select(c => new { c.IdArticulo, c.IdVariante, c.Cantidad })
                    .ToListAsync();

                var originales = lineasOriginales.ToDictionary(
                    c => (c.IdArticulo, IdVarianteUtil.Normalizar(c.IdVariante)),
                    c => c.Cantidad);

                foreach (var det in dto.Detalles)
                {
                    var clave = (det.IdArticulo.ToString(), IdVarianteUtil.Normalizar(det.IdVariante));
                    if (!originales.TryGetValue(clave, out var vendido))
                        return BadRequest($"Artículo {det.Descripcion} no pertenece a la venta original.");

                    if (det.Cantidad > vendido)
                        return BadRequest($"Cantidad devuelta de {det.Descripcion} supera la vendida.");
                }

                string tipoDocumentoReferenciaSunat = string.Empty;
                if (comprobante.IdTipoDocumento == 2 || comprobante.IdTipoDocumento == 6)
                {
                    tipoDocumentoReferenciaSunat = "01";
                    if (!string.IsNullOrEmpty(dto.Cabecera.Serie) && !char.IsLetter(dto.Cabecera.Serie[0]))
                        dto.Cabecera.Serie = dto.Cabecera.Serie;
                }
                else if (comprobante.IdTipoDocumento == 1 || comprobante.IdTipoDocumento == 5)
                {
                    tipoDocumentoReferenciaSunat = "03";
                    if (!string.IsNullOrEmpty(dto.Cabecera.Serie) && !char.IsLetter(dto.Cabecera.Serie[0]))
                        dto.Cabecera.Serie = dto.Cabecera.Serie;
                }

                if (dto.Cabecera.IdTipoDocumento <= 0 || string.IsNullOrWhiteSpace(dto.Cabecera.Serie))
                    return BadRequest("Tipo de documento o serie no válidos");

                // Asignar número de serie y correlativo si corresponde
                var correlativo = await _context.SerieCorrelativos
                    .Where(s => s.Serie == dto.Cabecera.Serie &&
                                s.IdAlmacen == dto.Cabecera.IdAlmacen &&
                                s.IdTipoDocumentoVenta == dto.Cabecera.IdTipoDocumento)
                    .FirstOrDefaultAsync();

                if (correlativo == null)
                {
                    correlativo = new SerieCorrelativo
                    {
                        IdAlmacen = dto.Cabecera.IdAlmacen,
                        IdTipoDocumentoVenta = dto.Cabecera.IdTipoDocumento,
                        Serie = dto.Cabecera.Serie,
                        Correlativo = 0,
                        Estado = true
                    };

                    _context.SerieCorrelativos.Add(correlativo);
                    await _context.SaveChangesAsync();
                }

                // Calcular el siguiente número sin incrementar aún el correlativo
                int siguienteNumero = correlativo.Correlativo + 1;
                dto.Cabecera.Numero = siguienteNumero;

                // El crédito debe afectar la caja original que emitió la venta.
                // Guardamos el usuario actual (quien emite la NC) para registrar
                // quién realizó la operación, pero asignamos como usuario de la
                // nota al cajero del comprobante original.
                var usuarioEmisorNc = dto.Cabecera.IdUsuario;

                // Validar que no exista una nota de crédito con la misma serie y número en este almacén para este tipo de documento
                var notaExistente = await _context.NotaDeCreditoCabeceras
                    .AnyAsync(n => n.IdAlmacen == dto.Cabecera.IdAlmacen &&
                                   n.IdTipoDocumento == dto.Cabecera.IdTipoDocumento &&
                                   n.Serie == dto.Cabecera.Serie &&
                                   n.Numero == dto.Cabecera.Numero &&
                                   n.Estado != "A"); // Excluir anuladas

                if (notaExistente)
                {
                    await transaction.RollbackAsync();
                    return BadRequest($"Ya existe una nota de crédito con la serie {dto.Cabecera.Serie} y número {dto.Cabecera.Numero} en este almacén para este tipo de documento.");
                }

                // Crear entidad cabecera
                var cabecera = new NotaDeCreditoCabecera
                {
                    IdTipoDocumento = dto.Cabecera.IdTipoDocumento,
                    Serie = dto.Cabecera.Serie,
                    Numero = dto.Cabecera.Numero,
                    Fecha = DateTime.Now,
                    Referencia = dto.Cabecera.Referencia,
                    IdMotivo = dto.Cabecera.IdMotivo,
                    IdCliente = dto.Cabecera.IdCliente,
                    Dniruc = dto.Cabecera.Dniruc,
                    Nombre = dto.Cabecera.Nombre,
                    Direccion = dto.Cabecera.Direccion,
                    SubTotal = dto.Cabecera.SubTotal,
                    Igv = dto.Cabecera.Igv,
                    Total = dto.Cabecera.Total,
                    Redondeo = dto.Cabecera.Redondeo,
                    Afavor = dto.Cabecera.AFavor,
                    // Se registra el cajero original para que el monto se reste en su caja
                    IdUsuario = comprobante.IdCajero,
                    IdAlmacen = dto.Cabecera.IdAlmacen,
                    Estado = "E",
                    FechaHoraRegistro = DateTime.Now,
                    Empleada = false,
                    IdUsuarioAnula = usuarioEmisorNc,
                    FechaHoraUsuarioAnula = DateTime.Now
                };

                _context.NotaDeCreditoCabeceras.Add(cabecera);
                await _context.SaveChangesAsync(); // Para generar el IdNC

                // Agregar detalles
                int item = 1;
                foreach (var d in dto.Detalles)
                {
                    var detalle = new NotaDeCreditoDetalle
                    {
                        IdNc = cabecera.IdNc,
                        Item = item++,
                        IdArticulo = d.IdArticulo.ToString(),
                        IdVariante = d.IdVariante,
                        Descripcion = d.Descripcion,
                        UnidadMedida = d.UnidadMedida,
                        Cantidad = d.Cantidad,
                        Precio = d.Precio,
                        PorcentajeDescuento = d.PorcentajeDescuento,
                        Total = d.Total
                    };

                    _context.NotaDeCreditoDetalles.Add(detalle);
                }

                // Registrar ingreso a almacén si corresponde
                if ((tipoLower == "electronica" || tipoLower == "interna" || tipoLower == "manual") &&
                    (dto.Cabecera.IdMotivo == "01" || dto.Cabecera.IdMotivo == "07" || dto.Cabecera.IdMotivo == "09"))
                {
                    var mov = new MovimientosCabecera
                    {
                        IdAlmacen = cabecera.IdAlmacen,
                        Tipo = "I",
                        Motivo = "NC",
                        Fecha = DateOnly.FromDateTime(cabecera.Fecha),
                        Descripcion = dto.Cabecera.IdMotivo == "09"
                            ? $"Ingreso por NC Anulacion POS {cabecera.Serie}-{cabecera.Numero:D8}"
                            : $"Ingreso por NC {cabecera.Serie}-{cabecera.Numero:D8}",
                        IdUsuario = cabecera.IdUsuario,
                        FechaHoraRegistro = DateTime.Now,
                        Estado = "A"
                    };
                    _context.MovimientosCabeceras.Add(mov);
                    await _context.SaveChangesAsync();

                    int itemMov = 1;
                    foreach (var d in dto.Detalles)
                    {
                        _context.MovimientosDetalles.Add(new MovimientosDetalle
                        {
                            IdMovimiento = mov.IdMovimiento,
                            Item = itemMov++,
                            IdArticulo = d.IdArticulo.ToString(),
                            IdVariante = IdVarianteUtil.Normalizar(d.IdVariante),
                            DescripcionArticulo = d.Descripcion,
                            Cantidad = d.Cantidad,
                            Valor = d.Precio
                        });

                        var stock = await IdVarianteUtil.BuscarStockAlmacenAsync(
                            _context.StockAlmacens, mov.IdAlmacen, d.IdArticulo.ToString());

                        int saldoInicial;
                        int saldoFinal;
                        var nvNc = IdVarianteUtil.Normalizar(d.IdVariante);
                        if (stock == null)
                        {
                            saldoInicial = 0;
                            saldoFinal = d.Cantidad;
                            _context.StockAlmacens.Add(new StockAlmacen
                            {
                                IdAlmacen = mov.IdAlmacen,
                                IdArticulo = d.IdArticulo.ToString(),
                                Stock = d.Cantidad,
                                StockMinimo = 0
                            });
                        }
                        else
                        {
                            saldoInicial = stock.Stock;
                            stock.Stock += d.Cantidad;
                            saldoFinal = stock.Stock;
                        }

                        var valor = d.Precio * (1 - d.PorcentajeDescuento);

                        _context.Kardices.Add(new Kardex
                        {
                            IdAlmacen = mov.IdAlmacen,
                            IdArticulo = d.IdArticulo.ToString(),
                            IdVariante = nvNc,
                            TipoMovimiento = "I",
                            Fecha = DateTime.Now,
                            SaldoInicial = saldoInicial,
                            Cantidad = d.Cantidad,
                            SaldoFinal = saldoFinal,
                            Valor = valor,
                            Origen = $"NC: {cabecera.Serie}-{cabecera.Numero}",
                            NoKardexGeneral = false
                        });
                    }
                }

                // Marcar en el comprobante original que ya tiene NC
                comprobante.GeneroNc = $"{cabecera.Serie}-{cabecera.Numero.ToString("D8")}";
                if (dto.Cabecera.IdMotivo == "01" || dto.Cabecera.IdMotivo == "09")
                {
                    // Motivo "01" (Devolución Total) y "09" (Anulación de Operación) anulan el comprobante
                    comprobante.Estado = "A";
                    // El usuario que emite la NC es quien anula el comprobante
                    comprobante.IdUsuarioAnula = usuarioEmisorNc;
                    comprobante.FechaHoraUsuarioAnula = ObtenerFechaHoraAnulacionComprobante(
                        dto.Cabecera.IdMotivo, comprobante.Fecha);
                }
                // Motivo "09" (Anulación de Operación) debe excluirse de estadísticas
                if (dto.Cabecera.IdMotivo == "09")
                {
                    comprobante.ExcluirDeEstadisticas = true;
                }
                await _context.SaveChangesAsync();

                // Incrementar correlativo solo después de que todo se guardó exitosamente
                if (correlativo != null)
                {
                    // Asegurar que el correlativo esté al menos en el número usado
                    if (correlativo.Correlativo < siguienteNumero)
                    {
                        correlativo.Correlativo = siguienteNumero;
                    }
                    else
                    {
                        // Si ya está igual o mayor, incrementar para la próxima nota
                        correlativo.Correlativo++;
                    }
                    await _context.SaveChangesAsync();
                }

                await transaction.CommitAsync();

                // Enviar a SUNAT
                if (enviarSunat)
                {
                    var almacen = await _context.Almacens.FirstOrDefaultAsync(a => a.IdAlmacen == cabecera.IdAlmacen);
                    if (almacen != null)
                    {
                        // Las notas de crédito siempre deben emitirse en soles, incluso
                        // cuando el almacén esté configurado para trabajar con dólares.
                        // Esto mantiene la coherencia con las boletas generadas en dichos
                        // almacenes, que también se emiten en moneda nacional.
                        var moneda = "PEN";

                        var dpdParts = (almacen.Dpd ?? "").Split(new[] { '-', ',' }, StringSplitOptions.RemoveEmptyEntries);
                        string distrito = dpdParts.Length > 0 ? dpdParts[0].Trim() : string.Empty;
                        string provincia = dpdParts.Length > 1 ? dpdParts[1].Trim() : string.Empty;
                        string departamento = dpdParts.Length > 2 ? dpdParts[2].Trim() : string.Empty;

                        var descripcionNota = cabecera.IdMotivo switch
                        {
                            "01" => "DEVOLUCIÓN TOTAL",
                            "07" => "DEVOLUCIÓN POR ÍTEM",
                            "09" => "ANULACIÓN DE LA OPERACIÓN",
                            _ => "OTROS"
                        };

                        var comprobanteSunat = new GSCommerceAPI.Models.SUNAT.DTOs.ComprobanteCabeceraDTO
                        {
                            IdComprobante = cabecera.IdNc,
                            TipoDocumento = "07",
                            TipoNotaCredito = cabecera.IdMotivo ?? "01", // SUNAT motivo
                            TipoDocumentoReferencia = tipoDocumentoReferenciaSunat,
                            SerieDocumentoReferencia =
                                tipoDocumentoReferenciaSunat == "01"
                                    ? $"F{comprobante.Serie}"
                                    : $"B{comprobante.Serie}",
                            NumeroDocumentoReferencia = comprobante.Numero,
                            DescripcionNotaCredito = descripcionNota,
                            Serie = cabecera.Serie,
                            Numero = cabecera.Numero,
                            FechaEmision = cabecera.Fecha,
                            HoraEmision = cabecera.Fecha.TimeOfDay,
                            Moneda = moneda,
                            RucEmisor = almacen.Ruc ?? string.Empty,
                            RazonSocialEmisor = almacen.RazonSocial ?? string.Empty,
                            DireccionEmisor = almacen.Direccion ?? string.Empty,
                            UbigeoEmisor = almacen.Ubigeo ?? string.Empty,
                            DocumentoCliente = cabecera.Dniruc ?? string.Empty,
                            TipoDocumentoCliente = (cabecera.Dniruc != null && cabecera.Dniruc.Length == 11) ? "6" : "1",
                            NombreCliente = cabecera.Nombre,
                            DireccionCliente = cabecera.Direccion ?? string.Empty,
                            DepartamentoEmisor = departamento,
                            ProvinciaEmisor = provincia,
                            DistritoEmisor = distrito,
                            SubTotal = cabecera.SubTotal,
                            Igv = cabecera.Igv,
                            Total = cabecera.Total,
                            MontoLetras = ConvertirMontoALetras(cabecera.Total, moneda),
                            Detalles = dto.Detalles.Select(d => new GSCommerceAPI.Models.SUNAT.DTOs.ComprobanteDetalleDTO
                            {
                                Item = d.Item,
                                CodigoItem = d.IdArticulo,
                                DescripcionItem = d.Descripcion,
                                UnidadMedida = d.UnidadMedida,
                                Cantidad = d.Cantidad,
                                PrecioUnitarioConIGV = d.Precio,
                                PrecioUnitarioSinIGV = cabecera.IdAlmacen == 1024 ? d.Precio : Math.Round(d.Precio / 1.18m, 2),
                                IGV = cabecera.IdAlmacen == 1024 ? 0m : Math.Round((d.Precio * d.Cantidad) - (d.Precio * d.Cantidad / 1.18m), 2)
                            }).ToList()
                        };

                        if (cabecera.IdAlmacen == 1024)
                        {
                            comprobanteSunat.Igv = 0m;
                            comprobanteSunat.SubTotal = Math.Round(comprobanteSunat.Detalles.Sum(d => d.TotalSinIGV), 2);
                            comprobanteSunat.Total = comprobanteSunat.SubTotal;
                        }

                        var (exito, mensajeSunat) = await _facturacion.EnviarComprobante(comprobanteSunat);
                        if (!exito)
                        {
                            return StatusCode(500, $"❌ SUNAT rechazó la nota de crédito: {mensajeSunat}");
                        }
                    }
                }

                return Ok(new
                {
                    Numero = cabecera.Numero,
                    Serie = cabecera.Serie,
                    cabecera.IdNc
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                var mensajeError = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                return StatusCode(500, $"💥 Error al emitir nota de crédito: {mensajeError}");
            }
        }

        /// <summary>
        /// Reenvía a SUNAT una nota de crédito ya emitida (pendiente o rechazada).
        /// Conserva el correlativo si nunca llegó a SUNAT; asigna uno nuevo solo si fue rechazada formalmente.
        /// </summary>
        [HttpPost("reenviar-sunat/{idNc:int}")]
        [Authorize]
        public async Task<IActionResult> ReenviarSunat(int idNc)
        {
            var cargo = User.FindFirst("Cargo")?.Value ?? string.Empty;
            if (!string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase))
                return Forbid();

            var cab = await _context.NotaDeCreditoCabeceras
                .FirstOrDefaultAsync(n => n.IdNc == idNc);
            if (cab == null)
                return NotFound("Nota de crédito no encontrada.");

            // NC manual/ticket no se declaran ante SUNAT
            if (cab.IdTipoDocumento == 10 || cab.IdTipoDocumento == 11)
                return BadRequest("Este tipo de nota de crédito no se envía a SUNAT.");

            if (string.Equals(cab.Estado, "A", StringComparison.OrdinalIgnoreCase))
                return BadRequest("La nota de crédito está anulada.");

            var comp = await _context.Comprobantes
                .FirstOrDefaultAsync(c => c.IdComprobante == idNc && c.EsNota);

            if (comp != null && comp.EnviadoSunat == true && comp.Estado)
                return BadRequest("La nota de crédito ya fue aceptada por SUNAT.");

            // Localizar el comprobante original (para armar la referencia SUNAT y actualizar GeneroNc)
            var generoNcActual = $"{cab.Serie}-{cab.Numero:D8}";
            var original = await _context.ComprobanteDeVentaCabeceras
                .FirstOrDefaultAsync(c => c.GeneroNc == generoNcActual && c.IdAlmacen == cab.IdAlmacen);

            if (original == null && !string.IsNullOrWhiteSpace(cab.Referencia))
            {
                var partes = cab.Referencia.Split('-', 2);
                if (partes.Length == 2 && int.TryParse(partes[1], out var numRef))
                {
                    var serieRef = partes[0].Trim();
                    original = await _context.ComprobanteDeVentaCabeceras
                        .FirstOrDefaultAsync(c =>
                            c.IdAlmacen == cab.IdAlmacen &&
                            c.Serie == serieRef &&
                            c.Numero == numRef);
                }
            }

            if (original == null)
                return BadRequest("No se encontró el comprobante original referenciado por la nota de crédito.");

            if (original.IdTipoDocumento != 1 && original.IdTipoDocumento != 2 && original.IdTipoDocumento != 5)
                return BadRequest("El comprobante original no admite reenvío electrónico de nota de crédito.");

            string tipoDocumentoReferenciaSunat = (original.IdTipoDocumento == 2 || original.IdTipoDocumento == 6)
                ? "01"
                : "03";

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

            // Solo cambia metadatos FE / correlativo. No crea otra NC, no toca
            // detalles, montos, stock, kardex ni caja.
            var numeroAnterior = cab.Numero;

            // Solo cambiar correlativo si llegó a SUNAT y fue rechazada formalmente
            if (!nuncaLlegoASunat)
            {
                var serieCorr = await _context.SerieCorrelativos
                    .FirstOrDefaultAsync(s => s.IdAlmacen == cab.IdAlmacen &&
                                              s.IdTipoDocumentoVenta == cab.IdTipoDocumento &&
                                              s.Serie == cab.Serie);

                int nuevoNumero = serieCorr != null ? serieCorr.Correlativo + 1 : cab.Numero + 1;

                // Evitar colisión si el correlativo quedó desfasado
                while (await _context.NotaDeCreditoCabeceras.AnyAsync(n =>
                           n.IdNc != cab.IdNc &&
                           n.IdAlmacen == cab.IdAlmacen &&
                           n.IdTipoDocumento == cab.IdTipoDocumento &&
                           n.Serie == cab.Serie &&
                           n.Numero == nuevoNumero &&
                           n.Estado != "A"))
                {
                    nuevoNumero++;
                }

                cab.Numero = nuevoNumero;
                if (serieCorr != null && serieCorr.Correlativo < nuevoNumero)
                    serieCorr.Correlativo = nuevoNumero;

                original.GeneroNc = $"{cab.Serie}-{cab.Numero:D8}";

                // Si ya se canjeó como pago, actualizar la referencia Serie-Numero en el pago
                if (cab.Empleada == true && numeroAnterior != cab.Numero)
                {
                    var datosAnterior = $"{cab.Serie}-{numeroAnterior:D8}";
                    var datosAnteriorSinPad = $"{cab.Serie}-{numeroAnterior}";
                    var datosNuevo = $"{cab.Serie}-{cab.Numero:D8}";

                    var pagosNc = await _context.DetallePagoVenta
                        .Where(p => p.IdTipoPagoVenta == 8 &&
                                    (p.Datos == datosAnterior || p.Datos == datosAnteriorSinPad))
                        .ToListAsync();

                    foreach (var pago in pagosNc)
                        pago.Datos = datosNuevo;
                }
            }

            // Actualiza el registro FE existente (IdNc + EsNota); no inserta otro comprobante FE aquí.
            // EnviarComprobante también hace upsert por IdComprobante+EsNota.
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

            var descripcionNota = cab.IdMotivo switch
            {
                "01" => "DEVOLUCIÓN TOTAL",
                "07" => "DEVOLUCIÓN POR ÍTEM",
                "09" => "ANULACIÓN DE LA OPERACIÓN",
                _ => "OTROS"
            };

            var detalles = await _context.NotaDeCreditoDetalles
                .Where(d => d.IdNc == cab.IdNc)
                .Select(d => new GSCommerceAPI.Models.SUNAT.DTOs.ComprobanteDetalleDTO
                {
                    Item = d.Item,
                    CodigoItem = d.IdArticulo ?? string.Empty,
                    DescripcionItem = d.Descripcion,
                    UnidadMedida = d.UnidadMedida ?? "NIU",
                    Cantidad = d.Cantidad ?? 0,
                    PrecioUnitarioConIGV = d.Precio ?? 0m,
                    PrecioUnitarioSinIGV = cab.IdAlmacen == 1024
                        ? (d.Precio ?? 0m)
                        : Math.Round((d.Precio ?? 0m) / 1.18m, 2),
                    IGV = cab.IdAlmacen == 1024
                        ? 0m
                        : Math.Round(((d.Precio ?? 0m) * (d.Cantidad ?? 0)) - ((d.Precio ?? 0m) * (d.Cantidad ?? 0) / 1.18m), 2)
                })
                .ToListAsync();

            if (!detalles.Any())
                return BadRequest("La nota de crédito no tiene detalle para enviar.");

            var comprobanteSunat = new GSCommerceAPI.Models.SUNAT.DTOs.ComprobanteCabeceraDTO
            {
                IdComprobante = cab.IdNc,
                TipoDocumento = "07",
                TipoNotaCredito = cab.IdMotivo ?? "01",
                TipoDocumentoReferencia = tipoDocumentoReferenciaSunat,
                SerieDocumentoReferencia =
                    tipoDocumentoReferenciaSunat == "01"
                        ? $"F{original.Serie}"
                        : $"B{original.Serie}",
                NumeroDocumentoReferencia = original.Numero,
                DescripcionNotaCredito = descripcionNota,
                Serie = cab.Serie,
                Numero = cab.Numero,
                FechaEmision = cab.Fecha,
                HoraEmision = cab.Fecha.TimeOfDay,
                Moneda = "PEN",
                RucEmisor = almacen.Ruc ?? string.Empty,
                RazonSocialEmisor = almacen.RazonSocial ?? string.Empty,
                DireccionEmisor = almacen.Direccion ?? string.Empty,
                UbigeoEmisor = almacen.Ubigeo ?? string.Empty,
                DocumentoCliente = cab.Dniruc ?? string.Empty,
                TipoDocumentoCliente = (cab.Dniruc != null && cab.Dniruc.Length == 11) ? "6" : "1",
                NombreCliente = cab.Nombre,
                DireccionCliente = cab.Direccion ?? string.Empty,
                DepartamentoEmisor = departamento,
                ProvinciaEmisor = provincia,
                DistritoEmisor = distrito,
                SubTotal = cab.SubTotal,
                Igv = cab.Igv,
                Total = cab.Total,
                MontoLetras = ConvertirMontoALetras(cab.Total, "PEN"),
                Detalles = detalles
            };

            if (cab.IdAlmacen == 1024)
            {
                comprobanteSunat.Igv = 0m;
                comprobanteSunat.SubTotal = Math.Round(comprobanteSunat.Detalles.Sum(d => d.TotalSinIGV), 2);
                comprobanteSunat.Total = comprobanteSunat.SubTotal;
            }

            var resp = await _facturacion.EnviarComprobante(comprobanteSunat);

            return resp.exito
                ? Ok(new { mensaje = resp.mensaje, numero = cab.Numero, serie = cab.Serie })
                : BadRequest(resp.mensaje);
        }

        [HttpGet("buscar")]
        [Authorize]
        public async Task<IActionResult> BuscarNotaCredito([FromQuery] string serie, [FromQuery] int numero, [FromQuery] int? idAlmacen = null, [FromQuery] int? idTipoDocumento = null)
        {
            if (string.IsNullOrWhiteSpace(serie))
                return BadRequest("Serie requerida");

            var query = _context.NotaDeCreditoCabeceras.Where(n => n.Serie == serie && n.Numero == numero);

            // Filtrar por almacén si se proporciona
            if (idAlmacen.HasValue && idAlmacen.Value > 0)
            {
                query = query.Where(n => n.IdAlmacen == idAlmacen.Value);
            }

            // Filtrar por tipo de documento si se proporciona
            if (idTipoDocumento.HasValue && idTipoDocumento.Value > 0)
            {
                query = query.Where(n => n.IdTipoDocumento == idTipoDocumento.Value);
            }

            var nota = await query.FirstOrDefaultAsync();

            if (nota == null)
                return NotFound("Nota de crédito no encontrada.");

            if (nota.Empleada == true)
                return BadRequest("Nota de crédito ya utilizada.");

            if (nota.IdMotivo == "09")
                return BadRequest("Esta nota de crédito no es canjeable (Anulación de Operación).");

            var almacenNombre = await _context.Almacens
                .Where(a => a.IdAlmacen == nota.IdAlmacen)
                .Select(a => a.Nombre)
                .FirstOrDefaultAsync();

            var dto = new NotaCreditoConsultaDTO
            {
                IdNc = nota.IdNc,
                Serie = nota.Serie,
                Numero = nota.Numero,
                Fecha = nota.Fecha,
                Nombre = nota.Nombre,
                Dniruc = nota.Dniruc,
                Almacen = almacenNombre ?? string.Empty,
                Total = nota.Total,
                Estado = nota.Estado,
                Empleada = nota.Empleada,
                IdMotivo = nota.IdMotivo
            };

            return Ok(dto);
        }

        [HttpGet("pdf/{id}")]
        [Authorize]
        public async Task<IActionResult> ObtenerPdf(int id)
        {
            var nc = await _context.NotaDeCreditoCabeceras
                .Include(n => n.NotaDeCreditoDetalles)
                .FirstOrDefaultAsync(n => n.IdNc == id);

            if (nc == null)
                return NotFound("No se encontró la nota de crédito.");

            var dto = new Models.DTOs.NotaCreditoPDFDTO
            {
                Serie = nc.Serie,
                Numero = nc.Numero,
                Fecha = DateOnly.FromDateTime(nc.Fecha),
                Referencia = nc.Referencia ?? string.Empty,
                Cliente = nc.Nombre,
                Dniruc = nc.Dniruc ?? string.Empty,
                Direccion = nc.Direccion ?? string.Empty,
                SubTotal = nc.SubTotal,
                Igv = nc.Igv,
                Total = nc.Total,
                Detalles = nc.NotaDeCreditoDetalles.Select(d => new Models.DTOs.NotaCreditoPDFDetalleDTO
                {
                    Codigo = d.IdArticulo,
                    Descripcion = d.Descripcion,
                    Cantidad = d.Cantidad ?? 0,
                    Precio = d.Precio ?? 0m,
                    Total = d.Total
                }).ToList()
            };

            var document = new Models.DTOs.NotaCreditoDocument(dto);
            var pdf = document.GeneratePdf();

            return File(pdf, "application/pdf", $"NC_{dto.Serie}-{dto.Numero:D8}.pdf");
        }

        [HttpGet("pdf-por-numero/{serie}/{numero}")]
        [Authorize]
        public async Task<IActionResult> ObtenerPdfPorNumero(string serie, int numero)
        {
            var nc = await _context.NotaDeCreditoCabeceras
                .Include(n => n.NotaDeCreditoDetalles)
                .FirstOrDefaultAsync(n => n.Serie == serie && n.Numero == numero);

            if (nc == null)
                return NotFound("No se encontró la nota de crédito.");

            return await ObtenerPdf(nc.IdNc);
        }


        [HttpGet("list")]
        [Authorize(Roles = "ADMINISTRADOR,CAJERO")]
        public async Task<IActionResult> ListarNotasCredito(
            [FromQuery] DateTime? desde,
            [FromQuery] DateTime? hasta,
            [FromQuery] string? dniruc,
            [FromQuery] int? idAlmacen)
        {
            var inicio = desde ?? DateTime.Today;
            var fin = hasta ?? DateTime.Today;

            var query = _context.VListadoNotaCredito1s
                .Where(n => n.Fecha >= DateOnly.FromDateTime(inicio) && n.Fecha <= DateOnly.FromDateTime(fin));

            if (!string.IsNullOrWhiteSpace(dniruc))
                query = query.Where(n => n.Dniruc.Contains(dniruc));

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

                    if (!userAlmacen.HasValue)
                        return Ok(new List<GSCommerce.Client.Models.NotaCreditoConsultaDTO>());

                    query = query.Where(n => n.IdAlmacen == userAlmacen.Value);
                }
                else
                {
                    return Ok(new List<GSCommerce.Client.Models.NotaCreditoConsultaDTO>());
                }
            }
            else if (idAlmacen.HasValue && idAlmacen.Value != 0)
            {
                query = query.Where(n => n.IdAlmacen == idAlmacen.Value);
            }

            var lista = await query
                .OrderByDescending(n => n.IdNc)
                .Select(n => new GSCommerce.Client.Models.NotaCreditoConsultaDTO
                {
                    IdNc = n.IdNc,
                    Serie = n.Serie,
                    Numero = n.Numero,
                    Fecha = n.Fecha.HasValue ? n.Fecha.Value.ToDateTime(TimeOnly.MinValue) : DateTime.MinValue,
                    Nombre = n.Nombre,
                    Dniruc = n.Dniruc,
                    Almacen = n.Almacen,
                    Total = n.Total,
                    Estado = n.Estado,
                    Empleada = n.Empleada,
                    Comprobante = n.Comprobante,
                    IdMotivo = n.IdMotivo
                })
                .ToListAsync();

            return Ok(lista);
        }

        private static string ConvertirMontoALetras(decimal monto, string moneda)
        {
            var enteros = (long)Math.Floor(monto);
            var decimales = (int)Math.Round((monto - enteros) * 100);

            string letras = NumeroALetras(enteros).ToUpper();
            var sufijo = moneda == "USD" ? "DOLARES" : "SOLES";

            return $"{letras} Y {decimales:D2}/100 {sufijo}";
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

        internal static bool PuedeEmitirAnulacionOperacion(DateTime fechaComprobante, string? cargo)
        {
            var fechaVenta = DateOnly.FromDateTime(fechaComprobante);
            var hoy = DateOnly.FromDateTime(DateTime.Now);

            if (fechaVenta == hoy)
                return true;

            return string.Equals(cargo, "ADMINISTRADOR", StringComparison.OrdinalIgnoreCase)
                   && fechaVenta == hoy.AddDays(-1);
        }

        internal static DateTime ObtenerFechaHoraAnulacionComprobante(string idMotivo, DateTime fechaComprobante)
        {
            if (!string.Equals(idMotivo, "09", StringComparison.Ordinal))
                return DateTime.Now;

            var fechaVenta = DateOnly.FromDateTime(fechaComprobante);
            var hoy = DateOnly.FromDateTime(DateTime.Now);

            // Anulación retroactiva (día anterior): registrar en la fecha de la venta para cuadrar esa caja.
            return fechaVenta < hoy ? fechaComprobante : DateTime.Now;
        }
    }
}