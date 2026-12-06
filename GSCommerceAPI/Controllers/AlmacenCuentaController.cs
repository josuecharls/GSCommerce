using GSCommerce.Client.Models;
using GSCommerceAPI.Data;
using GSCommerceAPI.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GSCommerceAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class AlmacenCuentaController : ControllerBase
    {
        private const int IdUsuarioSistemas = 4033;
        private readonly SyscharlesContext _context;

        public AlmacenCuentaController(SyscharlesContext context)
        {
            _context = context;
        }

        private bool EsUsuarioSistemas =>
            int.TryParse(User.FindFirst("userId")?.Value, out var userId) && userId == IdUsuarioSistemas;

        // GET: api/AlmacenCuenta/5
        [HttpGet("{idAlmacen}")]
        public async Task<ActionResult<IEnumerable<AlmacenCuentaDTO>>> GetCuentas(int idAlmacen)
        {
            if (!EsUsuarioSistemas)
                return Forbid();

            var existe = await _context.Almacens.AsNoTracking()
                .AnyAsync(a => a.IdAlmacen == idAlmacen);
            if (!existe)
                return NotFound(new { mensaje = "Almacén no encontrado." });

            var cuentas = await _context.AlmacenCuenta
                .AsNoTracking()
                .Where(c => c.IdAlmacen == idAlmacen)
                .Select(c => new AlmacenCuentaDTO
                {
                    IdAlmacenCuenta = c.IdAlmacenCuenta,
                    IdAlmacen = c.IdAlmacen,
                    Banco = c.Banco,
                    Cuenta = c.Cuenta,
                    Cci = c.Cci
                })
                .ToListAsync();

            return Ok(cuentas);
        }

        // POST: api/AlmacenCuenta/5
        [HttpPost("{idAlmacen}")]
        public async Task<IActionResult> SaveCuentas(int idAlmacen, List<AlmacenCuentaDTO>? cuentas)
        {
            if (!EsUsuarioSistemas)
                return Forbid();

            var existe = await _context.Almacens.AsNoTracking()
                .AnyAsync(a => a.IdAlmacen == idAlmacen);
            if (!existe)
                return NotFound(new { mensaje = "Almacén no encontrado." });

            cuentas ??= new List<AlmacenCuentaDTO>();

            var limpias = new List<AlmacenCuentum>();
            foreach (var c in cuentas)
            {
                var banco = (c.Banco ?? string.Empty).Trim();
                var cuenta = (c.Cuenta ?? string.Empty).Trim();
                var cci = (c.Cci ?? string.Empty).Trim();

                if (string.IsNullOrWhiteSpace(banco) && string.IsNullOrWhiteSpace(cuenta) && string.IsNullOrWhiteSpace(cci))
                    continue;

                if (string.IsNullOrWhiteSpace(banco) || string.IsNullOrWhiteSpace(cuenta))
                    return BadRequest(new { mensaje = "Cada cuenta debe tener Banco y N° Cuenta." });

                if (banco.Length > 30)
                    return BadRequest(new { mensaje = "El banco no puede superar 30 caracteres." });
                if (cuenta.Length > 20)
                    return BadRequest(new { mensaje = "El N° Cuenta no puede superar 20 caracteres." });
                if (cci.Length > 30)
                    return BadRequest(new { mensaje = "El CCI no puede superar 30 caracteres." });

                limpias.Add(new AlmacenCuentum
                {
                    IdAlmacen = idAlmacen,
                    Banco = banco,
                    Cuenta = cuenta,
                    Cci = cci
                });
            }

            var existentes = await _context.AlmacenCuenta
                .Where(c => c.IdAlmacen == idAlmacen)
                .ToListAsync();
            _context.AlmacenCuenta.RemoveRange(existentes);

            if (limpias.Count > 0)
                await _context.AlmacenCuenta.AddRangeAsync(limpias);

            await _context.SaveChangesAsync();
            return NoContent();
        }
    }
}
