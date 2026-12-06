using GSCommerce.Client.Models;
using GSCommerceAPI.Data;
using GSCommerceAPI.Models;
using GSCommerceAPI.Services.SUNAT;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GSCommerceAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class AlmacenController : ControllerBase
    {
        private const int IdUsuarioSistemas = 4033;
        private readonly SyscharlesContext _context;
        private readonly EmisorSunatService _emisorSunat;

        public AlmacenController(SyscharlesContext context, EmisorSunatService emisorSunat)
        {
            _context = context;
            _emisorSunat = emisorSunat;
        }

        private bool EsUsuarioSistemas =>
            int.TryParse(User.FindFirst("userId")?.Value, out var userId) && userId == IdUsuarioSistemas;

        private bool EsAdministrador =>
            User.IsInRole("ADMINISTRADOR");

        private bool PuedeCambiarEstadoAlmacen => EsUsuarioSistemas || EsAdministrador;

        // GET: api/almacen?soloActivos=true
        [HttpGet]
        public async Task<ActionResult<IEnumerable<AlmacenDTO>>> GetAlmacens([FromQuery] bool soloActivos = true)
        {
            var query = _context.Almacens.AsNoTracking().AsQueryable();
            if (soloActivos)
                query = query.Where(a => a.Estado);

            var almacenes = await query.OrderBy(a => a.Nombre).ToListAsync();
            var lista = new List<AlmacenDTO>();

            foreach (var a in almacenes)
            {
                var key = $"MonedaAlmacen_{a.IdAlmacen}";
                var config = await _context.Configuracions.FirstOrDefaultAsync(c => c.Configuracion1 == key);
                lista.Add(MapToDto(a, config?.Valor ?? "PEN", incluirSecretos: false));
            }

            return Ok(lista);
        }

        // GET: api/almacen/5
        [HttpGet("{id:int}")]
        public async Task<ActionResult<AlmacenDTO>> GetAlmacen(int id)
        {
            var almacen = await _context.Almacens.AsNoTracking().FirstOrDefaultAsync(a => a.IdAlmacen == id);
            if (almacen == null)
                return NotFound();

            var key = $"MonedaAlmacen_{almacen.IdAlmacen}";
            var config = await _context.Configuracions.FirstOrDefaultAsync(c => c.Configuracion1 == key);
            var dto = MapToDto(almacen, config?.Valor ?? "PEN", incluirSecretos: EsUsuarioSistemas);

            if (EsUsuarioSistemas && !string.IsNullOrWhiteSpace(almacen.Ruc))
            {
                var (greId, greSec) = await _emisorSunat.ObtenerGreCredentialsAsync(almacen.Ruc);
                dto.GreClientId = greId;
                dto.GreClientSecret = greSec;
                dto.TieneGreConfigurado = !string.IsNullOrWhiteSpace(greId) && !string.IsNullOrWhiteSpace(greSec);
                dto.TieneCertificadoConfigurado = TieneArchivoCertificado(almacen.Certificado);
            }

            return Ok(dto);
        }

        [HttpGet("list")]
        public async Task<ActionResult> GetAlmacenList(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10,
            [FromQuery] string? search = null)
        {
            var query = _context.Almacens.AsNoTracking().AsQueryable();

            if (!string.IsNullOrEmpty(search))
                query = query.Where(a => a.Nombre.Contains(search));

            var totalItems = await query.CountAsync();
            var almacenEntities = await query
                .OrderBy(a => a.Nombre)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            var almacenList = new List<AlmacenDTO>();
            foreach (var a in almacenEntities)
            {
                var key = $"MonedaAlmacen_{a.IdAlmacen}";
                var config = await _context.Configuracions.FirstOrDefaultAsync(c => c.Configuracion1 == key);
                almacenList.Add(MapToDto(a, config?.Valor ?? "PEN", incluirSecretos: false));
            }

            return Ok(new
            {
                TotalItems = totalItems,
                TotalPages = (int)Math.Ceiling((double)totalItems / pageSize),
                Data = almacenList
            });
        }

        /// <summary>
        /// Datos de emisor por RUC (para autocompletar al crear tienda de razón social existente).
        /// </summary>
        [HttpGet("emisor/{ruc}")]
        [Authorize]
        public async Task<ActionResult<AlmacenEmisorDTO>> GetEmisor(string ruc)
        {
            if (!EsUsuarioSistemas)
                return Forbid();

            ruc = (ruc ?? string.Empty).Trim();
            if (ruc.Length != 11 || !ruc.All(char.IsDigit))
                return BadRequest(new { mensaje = "RUC inválido." });

            var almacen = await _emisorSunat.ObtenerAlmacenEmisorAsync(ruc);
            if (almacen == null)
                return NotFound(new { mensaje = "No hay almacén con ese RUC." });

            var (greId, greSec) = await _emisorSunat.ObtenerGreCredentialsAsync(ruc);

            return Ok(new AlmacenEmisorDTO
            {
                Ruc = ruc,
                RazonSocial = almacen.RazonSocial,
                Abreviacion = almacen.Abreviacion,
                UsuarioSol = almacen.UsuarioSol,
                ClaveSol = almacen.ClaveSol,
                AfectoIgv = almacen.AfectoIgv,
                Certificado = almacen.Certificado,
                TieneCertificadoConfigurado = TieneArchivoCertificado(almacen.Certificado),
                TieneGreConfigurado = !string.IsNullOrWhiteSpace(greId) && !string.IsNullOrWhiteSpace(greSec),
                IdAlmacenReferencia = almacen.IdAlmacen
            });
        }

        /// <summary>
        /// One-shot: alinea Certificado/PasswordCertificado y GRE Configuracion con los valores
        /// que hoy funcionan en hardcode (evita romper firma al migrar a BD).
        /// </summary>
        [HttpPost("seed-sunat-creds")]
        [Authorize]
        public async Task<IActionResult> SeedSunatCreds()
        {
            if (!EsUsuarioSistemas)
                return Forbid();

            var (almacenes, configs) = await _emisorSunat.SeedCredencialesDesdeHardcodeAsync();
            return Ok(new
            {
                mensaje = "Credenciales SUNAT alineadas con archivos reales del VPS.",
                almacenesActualizados = almacenes,
                configuracionesUpsert = configs
            });
        }

        // POST: api/almacen (multipart)
        [HttpPost]
        [Authorize]
        [RequestSizeLimit(10_485_760)]
        public async Task<ActionResult<AlmacenDTO>> PostAlmacen([FromForm] AlmacenCreateForm form)
        {
            if (!EsUsuarioSistemas)
                return Forbid();

            var error = ValidarFormularioBase(form);
            if (error != null)
                return BadRequest(new { mensaje = error });

            var ruc = form.Ruc!.Trim();
            var emisorExistente = await _emisorSunat.ObtenerAlmacenEmisorAsync(ruc);

            string? nombreCert = null;
            string? passwordCert = null;
            string? usuarioSol;
            string? claveSol;
            string? razonSocial;
            string? abreviacion;
            bool afectoIgv;

            if (emisorExistente != null && !string.IsNullOrWhiteSpace(emisorExistente.Certificado))
            {
                // RUC existente: copiar credenciales
                nombreCert = emisorExistente.Certificado;
                passwordCert = emisorExistente.PasswordCertificado;
                usuarioSol = string.IsNullOrWhiteSpace(form.UsuarioSol) ? emisorExistente.UsuarioSol : form.UsuarioSol.Trim();
                claveSol = string.IsNullOrWhiteSpace(form.ClaveSol) ? emisorExistente.ClaveSol : form.ClaveSol.Trim();
                razonSocial = string.IsNullOrWhiteSpace(form.RazonSocial) ? emisorExistente.RazonSocial : form.RazonSocial.Trim();
                abreviacion = string.IsNullOrWhiteSpace(form.Abreviacion) ? emisorExistente.Abreviacion : form.Abreviacion.Trim();
                afectoIgv = form.AfectoIgv ?? emisorExistente.AfectoIgv;
            }
            else
            {
                // RUC nuevo: exige certificado + SOL + GRE
                if (form.ArchivoCertificado == null || form.ArchivoCertificado.Length == 0)
                    return BadRequest(new { mensaje = "Debe subir el certificado digital (.p12/.pfx) para un RUC nuevo." });
                if (string.IsNullOrWhiteSpace(form.PasswordCertificado))
                    return BadRequest(new { mensaje = "Debe indicar la contraseña del certificado." });
                if (string.IsNullOrWhiteSpace(form.UsuarioSol) || string.IsNullOrWhiteSpace(form.ClaveSol))
                    return BadRequest(new { mensaje = "Usuario SOL y Clave SOL son obligatorios para un RUC nuevo." });
                if (string.IsNullOrWhiteSpace(form.RazonSocial))
                    return BadRequest(new { mensaje = "Razón Social es obligatoria para un RUC nuevo." });
                if (string.IsNullOrWhiteSpace(form.GreClientId) || string.IsNullOrWhiteSpace(form.GreClientSecret))
                    return BadRequest(new { mensaje = "Client ID y Client Secret de API GRE son obligatorios para un RUC nuevo." });

                try
                {
                    nombreCert = await _emisorSunat.GuardarCertificadoEnDiscoAsync(
                        ruc, form.ArchivoCertificado, form.PasswordCertificado.Trim());
                }
                catch (Exception ex)
                {
                    return BadRequest(new { mensaje = ex.Message });
                }

                passwordCert = form.PasswordCertificado.Trim();
                usuarioSol = form.UsuarioSol.Trim();
                claveSol = form.ClaveSol.Trim();
                razonSocial = form.RazonSocial.Trim();
                abreviacion = string.IsNullOrWhiteSpace(form.Abreviacion) ? null : form.Abreviacion.Trim();
                afectoIgv = form.AfectoIgv ?? true;

                await _emisorSunat.UpsertGreCredentialsAsync(ruc, form.GreClientId.Trim(), form.GreClientSecret.Trim());
            }

            var almacen = new Almacen
            {
                Nombre = form.Nombre.Trim(),
                EsTienda = form.EsTienda ?? true,
                Direccion = form.Direccion.Trim(),
                Dpd = string.IsNullOrWhiteSpace(form.Dpd) ? null : form.Dpd.Trim(),
                Telefono = string.IsNullOrWhiteSpace(form.Telefono) ? null : form.Telefono.Trim(),
                Celular = string.IsNullOrWhiteSpace(form.Celular) ? null : form.Celular.Trim(),
                RazonSocial = razonSocial,
                Ruc = ruc,
                Estado = form.Estado ?? true,
                Ubigeo = string.IsNullOrWhiteSpace(form.Ubigeo) ? null : form.Ubigeo.Trim(),
                Certificado = nombreCert,
                PasswordCertificado = passwordCert,
                Abreviacion = abreviacion,
                UsuarioSol = usuarioSol,
                ClaveSol = claveSol,
                AfectoIgv = afectoIgv
            };

            _context.Almacens.Add(almacen);
            await _context.SaveChangesAsync();

            await _emisorSunat.UpsertConfigAsync(
                $"MonedaAlmacen_{almacen.IdAlmacen}",
                string.IsNullOrWhiteSpace(form.Moneda) ? "PEN" : form.Moneda.Trim().ToUpperInvariant(),
                $"Moneda del almacén {almacen.Nombre}");
            await _context.SaveChangesAsync();

            // Si RUC nuevo y se subió cert, propagar nombre/password a... ya está en esta fila.
            // Si RUC existente con GRE vacío pero form trae GRE, opcionalmente guardar:
            if (emisorExistente != null &&
                !string.IsNullOrWhiteSpace(form.GreClientId) &&
                !string.IsNullOrWhiteSpace(form.GreClientSecret))
            {
                await _emisorSunat.UpsertGreCredentialsAsync(ruc, form.GreClientId.Trim(), form.GreClientSecret.Trim());
                await _context.SaveChangesAsync();
            }

            return CreatedAtAction(nameof(GetAlmacen), new { id = almacen.IdAlmacen },
                MapToDto(almacen, form.Moneda ?? "PEN", incluirSecretos: true));
        }

        // PUT: api/almacen/5
        [HttpPut("{id:int}")]
        [Authorize]
        public async Task<IActionResult> PutAlmacen(int id, AlmacenDTO dto)
        {
            if (!EsUsuarioSistemas)
                return Forbid();

            if (dto == null)
                return BadRequest(new { mensaje = "Datos de almacén inválidos." });

            if (dto.IdAlmacen == 0)
                dto.IdAlmacen = id;

            if (id != dto.IdAlmacen)
                return BadRequest(new { mensaje = "El IdAlmacen no coincide con la ruta." });

            if (string.IsNullOrWhiteSpace(dto.Nombre) || string.IsNullOrWhiteSpace(dto.Direccion))
                return BadRequest(new { mensaje = "Nombre y dirección son obligatorios." });

            var ruc = string.IsNullOrWhiteSpace(dto.Ruc) ? null : dto.Ruc.Trim();
            if (ruc != null && (ruc.Length != 11 || !ruc.All(char.IsDigit)))
                return BadRequest(new { mensaje = "El RUC debe tener exactamente 11 dígitos." });

            var telefono = string.IsNullOrWhiteSpace(dto.Telefono) ? null : dto.Telefono.Trim();
            if (telefono != null && (telefono.Length < 6 || !telefono.All(char.IsDigit)))
                return BadRequest(new { mensaje = "El teléfono debe contener solo dígitos." });

            var celular = string.IsNullOrWhiteSpace(dto.Celular) ? null : dto.Celular.Trim();
            if (celular != null && (celular.Length != 9 || !celular.All(char.IsDigit)))
                return BadRequest(new { mensaje = "El celular debe tener exactamente 9 dígitos." });

            var ubigeo = string.IsNullOrWhiteSpace(dto.Ubigeo) ? null : dto.Ubigeo.Trim();
            if (ubigeo != null && (ubigeo.Length != 6 || !ubigeo.All(char.IsDigit)))
                return BadRequest(new { mensaje = "El ubigeo debe tener exactamente 6 dígitos." });

            var almacen = await _context.Almacens.FindAsync(id);
            if (almacen == null)
                return NotFound(new { mensaje = "Almacén no encontrado." });

            almacen.Nombre = dto.Nombre.Trim();
            almacen.EsTienda = dto.EsTienda;
            almacen.Direccion = dto.Direccion.Trim();
            almacen.Dpd = string.IsNullOrWhiteSpace(dto.Dpd) ? null : dto.Dpd.Trim();
            almacen.Telefono = telefono;
            almacen.Celular = celular;
            almacen.RazonSocial = string.IsNullOrWhiteSpace(dto.RazonSocial) ? null : dto.RazonSocial.Trim();
            almacen.Ruc = ruc;
            almacen.Ubigeo = ubigeo;
            almacen.Abreviacion = string.IsNullOrWhiteSpace(dto.Abreviacion) ? null : dto.Abreviacion.Trim();
            almacen.AfectoIgv = dto.AfectoIgv;

            if (!string.IsNullOrWhiteSpace(dto.UsuarioSol))
                almacen.UsuarioSol = dto.UsuarioSol.Trim();
            if (!string.IsNullOrWhiteSpace(dto.ClaveSol))
                almacen.ClaveSol = dto.ClaveSol.Trim();
            if (!string.IsNullOrWhiteSpace(dto.PasswordCertificado))
                almacen.PasswordCertificado = dto.PasswordCertificado.Trim();

            await _context.SaveChangesAsync();

            if (ruc != null &&
                !string.IsNullOrWhiteSpace(dto.GreClientId) &&
                !string.IsNullOrWhiteSpace(dto.GreClientSecret))
            {
                await _emisorSunat.UpsertGreCredentialsAsync(ruc, dto.GreClientId, dto.GreClientSecret);
                await _context.SaveChangesAsync();
            }

            // Propagar credenciales cert/SOL a otros almacenes del mismo RUC
            if (ruc != null)
            {
                await PropagarCredencialesRucAsync(ruc, almacen);
            }

            return NoContent();
        }

        /// <summary>
        /// Actualiza certificado digital (archivo + password) y/o GRE del RUC del almacén.
        /// </summary>
        [HttpPut("{id:int}/sunat")]
        [Authorize]
        [RequestSizeLimit(10_485_760)]
        public async Task<IActionResult> PutSunat(int id, [FromForm] AlmacenSunatForm form)
        {
            if (!EsUsuarioSistemas)
                return Forbid();

            var almacen = await _context.Almacens.FindAsync(id);
            if (almacen == null)
                return NotFound(new { mensaje = "Almacén no encontrado." });

            if (string.IsNullOrWhiteSpace(almacen.Ruc))
                return BadRequest(new { mensaje = "El almacén no tiene RUC. Guarde el RUC primero." });

            var ruc = almacen.Ruc.Trim();

            if (!string.IsNullOrWhiteSpace(form.UsuarioSol))
                almacen.UsuarioSol = form.UsuarioSol.Trim();
            if (!string.IsNullOrWhiteSpace(form.ClaveSol))
                almacen.ClaveSol = form.ClaveSol.Trim();
            if (!string.IsNullOrWhiteSpace(form.RazonSocial))
                almacen.RazonSocial = form.RazonSocial.Trim();
            if (!string.IsNullOrWhiteSpace(form.Abreviacion))
                almacen.Abreviacion = form.Abreviacion.Trim();
            if (form.AfectoIgv.HasValue)
                almacen.AfectoIgv = form.AfectoIgv.Value;

            if (form.ArchivoCertificado != null && form.ArchivoCertificado.Length > 0)
            {
                if (string.IsNullOrWhiteSpace(form.PasswordCertificado))
                    return BadRequest(new { mensaje = "Indique la contraseña del certificado a subir." });

                try
                {
                    var nombre = await _emisorSunat.GuardarCertificadoEnDiscoAsync(
                        ruc, form.ArchivoCertificado, form.PasswordCertificado.Trim());
                    almacen.Certificado = nombre;
                    almacen.PasswordCertificado = form.PasswordCertificado.Trim();
                }
                catch (Exception ex)
                {
                    return BadRequest(new { mensaje = ex.Message });
                }
            }
            else if (!string.IsNullOrWhiteSpace(form.PasswordCertificado))
            {
                // Solo rotar password: validar contra archivo existente
                var nombre = almacen.Certificado;
                if (string.IsNullOrWhiteSpace(nombre))
                    return BadRequest(new { mensaje = "No hay certificado configurado para actualizar solo la contraseña." });

                var ruta = Path.Combine(_emisorSunat.CarpetaCertificados, Path.GetFileName(nombre));
                if (!System.IO.File.Exists(ruta))
                    return BadRequest(new { mensaje = $"No se encontró el archivo {nombre} en Certificados." });

                var bytes = await System.IO.File.ReadAllBytesAsync(ruta);
                if (!EmisorSunatService.TryValidarPfx(bytes, form.PasswordCertificado.Trim(), out var err))
                    return BadRequest(new { mensaje = err });

                almacen.PasswordCertificado = form.PasswordCertificado.Trim();
            }

            if (!string.IsNullOrWhiteSpace(form.GreClientId) && !string.IsNullOrWhiteSpace(form.GreClientSecret))
            {
                await _emisorSunat.UpsertGreCredentialsAsync(ruc, form.GreClientId.Trim(), form.GreClientSecret.Trim());
            }

            await _context.SaveChangesAsync();
            await PropagarCredencialesRucAsync(ruc, almacen);

            return Ok(new { mensaje = "Credenciales SUNAT actualizadas." });
        }

        // PATCH: api/almacen/5/estado — ADMINISTRADOR o sistemas (ocultar/mostrar en reportes)
        [HttpPatch("{id:int}/estado")]
        [Authorize(Roles = "ADMINISTRADOR")]
        public async Task<IActionResult> SetAlmacenEstado(int id, [FromBody] AlmacenEstadoDTO request)
        {
            if (!PuedeCambiarEstadoAlmacen)
                return Forbid();

            var almacen = await _context.Almacens.FindAsync(id);
            if (almacen == null)
                return NotFound();

            almacen.Estado = request.Estado;
            await _context.SaveChangesAsync();
            return NoContent();
        }

        private async Task PropagarCredencialesRucAsync(string ruc, Almacen origen)
        {
            var hermanos = await _context.Almacens
                .Where(a => a.Ruc == ruc && a.IdAlmacen != origen.IdAlmacen)
                .ToListAsync();

            foreach (var h in hermanos)
            {
                if (!string.IsNullOrWhiteSpace(origen.Certificado))
                    h.Certificado = origen.Certificado;
                if (!string.IsNullOrWhiteSpace(origen.PasswordCertificado))
                    h.PasswordCertificado = origen.PasswordCertificado;
                if (!string.IsNullOrWhiteSpace(origen.UsuarioSol))
                    h.UsuarioSol = origen.UsuarioSol;
                if (!string.IsNullOrWhiteSpace(origen.ClaveSol))
                    h.ClaveSol = origen.ClaveSol;
                if (!string.IsNullOrWhiteSpace(origen.RazonSocial))
                    h.RazonSocial = origen.RazonSocial;
                if (!string.IsNullOrWhiteSpace(origen.Abreviacion))
                    h.Abreviacion = origen.Abreviacion;
                h.AfectoIgv = origen.AfectoIgv;
            }

            if (hermanos.Count > 0)
                await _context.SaveChangesAsync();
        }

        private bool TieneArchivoCertificado(string? nombre)
        {
            if (string.IsNullOrWhiteSpace(nombre))
                return false;
            var ruta = Path.Combine(_emisorSunat.CarpetaCertificados, Path.GetFileName(nombre));
            return System.IO.File.Exists(ruta);
        }

        private static string? ValidarFormularioBase(AlmacenCreateForm form)
        {
            if (string.IsNullOrWhiteSpace(form.Nombre))
                return "El nombre es obligatorio.";
            if (string.IsNullOrWhiteSpace(form.Direccion))
                return "La dirección es obligatoria.";
            if (string.IsNullOrWhiteSpace(form.Ruc) || form.Ruc.Trim().Length != 11 || !form.Ruc.Trim().All(char.IsDigit))
                return "El RUC debe tener exactamente 11 dígitos.";
            if (!string.IsNullOrWhiteSpace(form.Ubigeo))
            {
                var u = form.Ubigeo.Trim();
                if (u.Length != 6 || !u.All(char.IsDigit))
                    return "El ubigeo debe tener exactamente 6 dígitos.";
            }
            return null;
        }

        private static AlmacenDTO MapToDto(Almacen a, string moneda, bool incluirSecretos) => new()
        {
            IdAlmacen = a.IdAlmacen,
            Nombre = a.Nombre,
            EsTienda = a.EsTienda,
            Direccion = a.Direccion,
            Dpd = a.Dpd,
            Telefono = a.Telefono,
            Celular = a.Celular,
            RazonSocial = a.RazonSocial,
            Ruc = a.Ruc,
            Estado = a.Estado,
            Ubigeo = a.Ubigeo,
            Moneda = moneda,
            Certificado = a.Certificado,
            Abreviacion = a.Abreviacion,
            AfectoIgv = a.AfectoIgv,
            UsuarioSol = incluirSecretos ? a.UsuarioSol : null,
            ClaveSol = incluirSecretos ? a.ClaveSol : null,
            PasswordCertificado = incluirSecretos ? a.PasswordCertificado : null,
            TieneCertificadoConfigurado = !string.IsNullOrWhiteSpace(a.Certificado)
        };

        public class AlmacenCreateForm
        {
            public string Nombre { get; set; } = string.Empty;
            public string Direccion { get; set; } = string.Empty;
            public string? Dpd { get; set; }
            public string? Telefono { get; set; }
            public string? Celular { get; set; }
            public string? RazonSocial { get; set; }
            public string? Ruc { get; set; }
            public string? Ubigeo { get; set; }
            public bool? EsTienda { get; set; }
            public bool? Estado { get; set; }
            public string? Abreviacion { get; set; }
            public string? UsuarioSol { get; set; }
            public string? ClaveSol { get; set; }
            public bool? AfectoIgv { get; set; }
            public string? Moneda { get; set; }
            public string? PasswordCertificado { get; set; }
            public string? GreClientId { get; set; }
            public string? GreClientSecret { get; set; }
            public IFormFile? ArchivoCertificado { get; set; }
        }

        public class AlmacenSunatForm
        {
            public string? RazonSocial { get; set; }
            public string? Abreviacion { get; set; }
            public string? UsuarioSol { get; set; }
            public string? ClaveSol { get; set; }
            public bool? AfectoIgv { get; set; }
            public string? PasswordCertificado { get; set; }
            public string? GreClientId { get; set; }
            public string? GreClientSecret { get; set; }
            public IFormFile? ArchivoCertificado { get; set; }
        }
    }
}
